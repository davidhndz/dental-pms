import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { useState } from 'react';
import { Link } from 'react-router';
import {
  closeDay,
  formatMoney,
  getCloseDay,
  reportKeys,
  splitItems,
  type AttentionItem,
} from './report-api';

function Items({ items }: { items: AttentionItem[] }) {
  return (
    <ul className="attention-list">
      {items.map((item, index) => (
        <li key={`${item.kind}-${index}`} className={item.blocking ? 'blocking' : undefined}>
          <div>
            <strong>{item.title}</strong>
            {item.patientName && item.patientId && (
              <>
                {' · '}
                <Link to={`/patients/${item.patientId}`}>{item.patientName}</Link>
              </>
            )}
            <small className="muted">{item.detail}</small>
          </div>
          <Link className="secondary-button" to={item.actionLink}>
            {item.actionLabel}
          </Link>
        </li>
      ))}
    </ul>
  );
}

/** End of day: only what still needs someone, the day's totals, and a close that records who did it. */
export function CloseDayPanel() {
  const today = DateTime.local().toISODate()!;
  const [day, setDay] = useState(today);
  const [note, setNote] = useState('');
  const queryClient = useQueryClient();
  const data = useQuery({
    queryKey: reportKeys.closeDay(day),
    queryFn: ({ signal }) => getCloseDay(day, signal),
  });
  const close = useMutation({
    mutationFn: (acknowledge: boolean) => closeDay(day, note, acknowledge),
    onSuccess: (result) => {
      setNote('');
      queryClient.setQueryData(reportKeys.closeDay(day), result);
    },
  });

  const split = data.data ? splitItems(data.data.items) : null;
  const totals = data.data?.closed?.totals ?? data.data?.totals;
  return (
    <section aria-label="Close the day">
      <div className="inline-actions report-date">
        <label>
          Day{' '}
          <input
            type="date"
            max={today}
            value={day}
            onChange={(event) => event.target.value && setDay(event.target.value)}
          />
        </label>
      </div>
      {data.isPending && <p role="status">Loading the day…</p>}
      {data.isError && <p role="alert">{data.error.message}</p>}
      {data.data && split && totals && (
        <>
          <div className="dashboard-summary">
            <div className="surface dashboard-metric">
              <small>Production</small>
              <strong>{formatMoney(totals.production)}</strong>
            </div>
            <div className="surface dashboard-metric">
              <small>Collections</small>
              <strong>{formatMoney(totals.collections)}</strong>
              {Object.keys(data.data.totals.collectionsByMethod).length > 0 && (
                <small className="muted">
                  {Object.entries(data.data.totals.collectionsByMethod)
                    .map(([method, amount]) => `${method} ${formatMoney(amount)}`)
                    .join(' · ')}
                </small>
              )}
            </div>
            <div className="surface dashboard-metric">
              <small>Adjustments</small>
              <strong>{formatMoney(totals.adjustments)}</strong>
            </div>
            <div className="surface dashboard-metric">
              <small>Visits seen</small>
              <strong>{data.data.totals.visitsSeen}</strong>
            </div>
          </div>

          <h2>Needs attention today</h2>
          {split.today.length === 0 ? (
            <p className="muted">Nothing left open for this day.</p>
          ) : (
            <Items items={split.today} />
          )}
          {split.later.length > 0 && (
            <>
              <h2>For tomorrow</h2>
              <Items items={split.later} />
            </>
          )}

          {data.data.closed ? (
            <p role="status" className="surface form-surface">
              Closed by {data.data.closed.closedBy} at{' '}
              {DateTime.fromISO(data.data.closed.closedAt).toLocaleString(DateTime.DATETIME_MED)}
              {data.data.closed.openItems > 0 && ` with ${data.data.closed.openItems} open`}
              {data.data.closed.note && ` — “${data.data.closed.note}”`}
            </p>
          ) : (
            <form
              className="sub-form"
              onSubmit={(event) => {
                event.preventDefault();
                close.mutate(split.today.length > 0);
              }}
            >
              {split.today.length > 0 && (
                <label>
                  Why close with {split.today.length} open item{split.today.length === 1 ? '' : 's'}
                  ?
                  <input
                    required
                    maxLength={500}
                    value={note}
                    onChange={(event) => setNote(event.target.value)}
                  />
                </label>
              )}
              {close.isError && (
                <p className="error" role="alert">
                  {close.error.message}
                </p>
              )}
              <div className="inline-actions">
                <button className="primary-button" disabled={close.isPending}>
                  {split.today.length > 0 ? 'Close anyway' : 'Close the day'}
                </button>
              </div>
            </form>
          )}
        </>
      )}
    </section>
  );
}
