import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { usd } from '../billing/ledger-api';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import {
  feeSchedulesKey,
  loadFeeSchedules,
  readDirectory,
  saveFeeSchedule,
  type DirectoryEntry,
  type FeeSchedule,
} from './practice-api';

/**
 * Fee schedules: a set of fees, such as an insurer's contracted fees, that replaces the office fee for the patients
 * assigned to it. A procedure left blank keeps the office fee.
 */
export function FeeScheduleSettings() {
  const schedules = useQuery({
    queryKey: feeSchedulesKey,
    queryFn: ({ signal }) => loadFeeSchedules(signal),
  });
  const procedures = useQuery({
    queryKey: ['settings-directory', 'procedures'],
    queryFn: ({ signal }) => readDirectory('procedures', signal),
  });
  const [selected, setSelected] = useState<string | 'new' | null>(null);

  if (schedules.isPending || procedures.isPending)
    return <p role="status">Loading fee schedules…</p>;
  if (schedules.isError || procedures.isError)
    return (
      <p role="alert" className="error">
        Unable to load fee schedules.
      </p>
    );

  const current =
    selected === 'new'
      ? undefined
      : (schedules.data.find((item) => item.id === selected) ?? schedules.data[0]);
  const catalog = procedures.data.filter((item) => item.active);

  return (
    <section className="surface form-surface" aria-labelledby="fee-schedules-heading">
      <div className="section-heading">
        <h2 id="fee-schedules-heading">Fee schedules</h2>
        <button className="secondary-button" onClick={() => setSelected('new')}>
          New fee schedule
        </button>
      </div>
      <p className="muted">
        Patients on a fee schedule are quoted its fees. Leave a fee blank to charge the office fee
        for that procedure. Office fees are set in the procedure catalog.
      </p>
      {schedules.data.length > 0 && (
        <nav className="workspace-tabs" aria-label="Fee schedules">
          {schedules.data.map((item) => (
            <button
              key={item.id}
              aria-pressed={selected !== 'new' && current?.id === item.id}
              className={selected !== 'new' && current?.id === item.id ? 'selected' : ''}
              onClick={() => setSelected(item.id)}
            >
              {item.name}
              {item.active ? '' : ' (inactive)'}
            </button>
          ))}
        </nav>
      )}
      <ScheduleEditor
        key={current ? `${current.id}-${current.version}` : 'new'}
        schedule={current}
        catalog={catalog}
        onSaved={(saved) => setSelected(saved.id)}
      />
    </section>
  );
}

function ScheduleEditor({
  schedule,
  catalog,
  onSaved,
}: {
  schedule?: FeeSchedule;
  catalog: DirectoryEntry[];
  onSaved: (saved: FeeSchedule) => void;
}) {
  const queryClient = useQueryClient();
  const [name, setName] = useState(schedule?.name ?? '');
  const [active, setActive] = useState(schedule?.active ?? true);
  const [fees, setFees] = useState<Record<string, string>>(() =>
    Object.fromEntries((schedule?.entries ?? []).map((entry) => [entry.procedureId, entry.fee])),
  );
  const invalid = Object.values(fees).some(
    (fee) => fee.trim() !== '' && !/^\d+(\.\d{1,2})?$/.test(fee.trim()),
  );

  const save = useMutation({
    mutationFn: () =>
      saveFeeSchedule(
        {
          name: name.trim(),
          active,
          entries: Object.entries(fees)
            .filter(([, fee]) => fee.trim() !== '')
            .map(([procedureId, fee]) => ({ procedureId, fee: Number(fee).toFixed(2) })),
        },
        schedule,
      ),
    onSuccess: async (saved) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: feeSchedulesKey }),
        queryClient.invalidateQueries({ queryKey: ['treatment-catalog'] }),
      ]);
      onSaved(saved);
    },
  });

  function submit(event: FormEvent) {
    event.preventDefault();
    if (name.trim() && !invalid) save.mutate();
  }

  return (
    <form onSubmit={submit} aria-label={schedule ? `Edit ${schedule.name}` : 'New fee schedule'}>
      <div className="form-grid">
        <div className="field">
          <label htmlFor="fee-schedule-name">Name</label>
          <input
            id="fee-schedule-name"
            required
            maxLength={100}
            value={name}
            onChange={(event) => setName(event.target.value)}
          />
        </div>
        <label className="checkbox">
          <input
            type="checkbox"
            checked={active}
            onChange={(event) => setActive(event.target.checked)}
          />
          Active
        </label>
      </div>
      <table className="data-table fee-table">
        <thead>
          <tr>
            <th scope="col">Code</th>
            <th scope="col">Procedure</th>
            <th scope="col">Office fee</th>
            <th scope="col">Schedule fee</th>
          </tr>
        </thead>
        <tbody>
          {catalog.map((item) => (
            <tr key={item.id}>
              <td>
                <span className="procedure-code">{item.code}</span>
              </td>
              <td>{item.name}</td>
              <td>{item.fee ? usd(item.fee) : '—'}</td>
              <td>
                <input
                  aria-label={`${item.name} fee on this schedule`}
                  inputMode="decimal"
                  placeholder={item.fee}
                  value={fees[item.id] ?? ''}
                  onChange={(event) => setFees({ ...fees, [item.id]: event.target.value })}
                />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {invalid && <p className="error">Enter each fee as an amount such as 125 or 125.50.</p>}
      {save.isError && (
        <p className="error" role="alert">
          {save.error instanceof ApiError ? save.error.message : 'Unable to save the fee schedule.'}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={!name.trim() || invalid || save.isPending}>
          {save.isPending ? 'Saving…' : 'Save fee schedule'}
        </button>
      </div>
    </form>
  );
}
