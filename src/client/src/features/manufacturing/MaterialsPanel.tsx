import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { useState } from 'react';
import { ApiError } from '../../lib/http';
import { loadMaterials, productionKey, productionPost, type Materials } from './production-api';

const materialsKey = [...productionKey, 'materials'];

function Gauge({ value, max, low }: { value: number; max: number; low?: boolean }) {
  return (
    <span
      className={`resin-gauge wide${low ? ' low' : ''}`}
      role="img"
      aria-label={`${Math.round(value)} of ${Math.round(max)} millilitres`}
    >
      <span style={{ width: `${Math.min(100, (value / Math.max(1, max)) * 100)}%` }} />
    </span>
  );
}

/** What is loaded in each printer, what is on the shelf, and what the printers have been reporting. */
export function MaterialsPanel({ zone }: { zone: string }) {
  const queryClient = useQueryClient();
  const materials = useQuery({
    queryKey: materialsKey,
    queryFn: ({ signal }) => loadMaterials(signal),
    refetchInterval: 5_000,
  });
  const [message, setMessage] = useState('');
  const act = useMutation({
    mutationFn: (action: () => Promise<unknown>) => action(),
    onSuccess: async () => {
      setMessage('');
      await queryClient.invalidateQueries({ queryKey: productionKey });
    },
    onError: (error) =>
      setMessage(error instanceof ApiError ? error.message : 'That could not be done.'),
  });

  if (materials.isPending) return <p role="status">Loading materials…</p>;
  if (materials.isError) return <p role="alert">Unable to load materials.</p>;
  const data: Materials = materials.data;

  return (
    <div className="materials-panel">
      {message && (
        <p className="error" role="alert">
          {message}
        </p>
      )}
      <section className="panel" aria-label="Printer tanks">
        <h2>Printer tanks</h2>
        <ul className="tank-list">
          {data.printers.map((printer) => {
            const low = printer.tankMl / Math.max(1, printer.tankCapacityMl) < 0.2;
            const sameResin = data.lots.filter(
              (lot) =>
                lot.resinTag === printer.loadedResinTag &&
                lot.remainingMl > 0 &&
                lot.daysToExpiry >= 0,
            );
            const best = sameResin.find((lot) => lot.daysToExpiry > 30) ?? sameResin[0];
            return (
              <li key={printer.id} className="tank-row">
                <div>
                  <strong>
                    <span className={`printer-dot state-${printer.state}`} aria-hidden="true" />{' '}
                    {printer.name}
                  </strong>
                  <span className="muted">
                    {' '}
                    · {printer.resinName ?? 'No resin loaded'} · {printer.state}
                  </span>
                </div>
                <Gauge value={printer.tankMl} max={printer.tankCapacityMl} low={low} />
                <span className={low ? 'case-alert' : 'muted'}>
                  {Math.round(printer.tankMl)} of {Math.round(printer.tankCapacityMl)} mL
                  {low ? ' · low' : ''}
                </span>
                <span className="muted">
                  Vat {printer.vatPrintCount} of {printer.vatLifePrints} prints
                </span>
                <span className="inline-actions">
                  <button
                    className="secondary-button"
                    type="button"
                    disabled={!best || act.isPending}
                    title={
                      best ? `Fill from lot ${best.lotCode}` : 'No usable bottle of this resin'
                    }
                    onClick={() =>
                      act.mutate(() =>
                        productionPost(`printers/${printer.id}/refill`, { lotId: best!.id }),
                      )
                    }
                  >
                    Refill
                  </button>
                  <button
                    className="secondary-button"
                    type="button"
                    disabled={act.isPending}
                    onClick={() =>
                      act.mutate(() => productionPost(`printers/${printer.id}/replace-vat`, {}))
                    }
                  >
                    Replace vat
                  </button>
                </span>
              </li>
            );
          })}
        </ul>
      </section>
      <section className="panel" aria-label="Resin stock">
        <h2>Resin on the shelf</h2>
        <table className="data-table">
          <thead>
            <tr>
              <th>Resin</th>
              <th>Lot</th>
              <th>Left</th>
              <th>Expires</th>
              <th>Price per mL</th>
            </tr>
          </thead>
          <tbody>
            {data.lots.map((lot) => {
              const resin = data.resins.find((item) => item.tag === lot.resinTag);
              return (
                <tr key={lot.id}>
                  <td>{lot.resinName}</td>
                  <td>{lot.lotCode}</td>
                  <td>
                    {Math.round(lot.remainingMl)} of {Math.round(lot.volumeMl)} mL
                  </td>
                  <td className={lot.daysToExpiry <= 30 ? 'case-alert' : undefined}>
                    {DateTime.fromISO(lot.expiresOn).toFormat('LLL d, yyyy')}
                    {lot.daysToExpiry < 0
                      ? ' · expired'
                      : lot.daysToExpiry <= 30
                        ? ` · ${lot.daysToExpiry} days`
                        : ''}
                  </td>
                  <td>
                    {resin ? `$${resin.costPerMl.toFixed(3)}` : ''}
                    {resin?.estimate ? ' (estimate)' : ''}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
        <p className="muted">
          Prices marked estimate are demo values. SprintRay&apos;s published 1 kg prices for Die and
          Model, Surgical Guide, Ceramic Crown and NightGuard Flex are treated as about 1,000 mL.
        </p>
      </section>
      <section className="panel" aria-label="Printer activity">
        <h2>Printer activity</h2>
        {data.events.length === 0 && <p className="muted">Nothing reported yet.</p>}
        <ul className="event-list">
          {data.events.map((event) => (
            <li key={event.id} className={`event-${event.severity}`}>
              <span className="muted">
                {DateTime.fromISO(event.at, { zone }).toFormat('LLL d, h:mm:ss a')}
              </span>{' '}
              {event.message}
            </li>
          ))}
        </ul>
      </section>
    </div>
  );
}
