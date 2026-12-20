import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { Link } from 'react-router';
import { displayAppointmentDate } from '../scheduling/schedule-time';
import {
  actionsFor,
  actOnLabCase,
  labKeys,
  listLabCases,
  statusLabels,
  type LabAction,
  type LabCase,
} from './lab-api';

/** Outside-lab work beside in-house printing: what to send, what's at the lab, what's back, and what's at risk. */
export function LabCasesPanel({ timezone }: { timezone: string }) {
  const queryClient = useQueryClient();
  const cases = useQuery({
    queryKey: labKeys.cases,
    queryFn: ({ signal }) => listLabCases(signal),
  });
  const act = useMutation({
    mutationFn: ({ item, action }: { item: LabCase; action: LabAction }) =>
      actOnLabCase(item, action),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: labKeys.cases }),
  });

  if (cases.isPending) return <p role="status">Loading lab cases…</p>;
  if (cases.isError) return <p role="alert">Unable to load lab cases.</p>;
  const atRisk = cases.data.filter((item) => item.risk);
  const rest = cases.data.filter((item) => !item.risk);
  const date = (value: string) => displayAppointmentDate(value, timezone);

  const row = (item: LabCase) => (
    <tr key={item.id} className={item.risk ? 'risk-row' : undefined}>
      <td>
        <Link to={`/patients/${item.patientId}`}>{item.patientName}</Link>
      </td>
      <td>
        {item.description}
        {item.toothNumber ? ` · #${item.toothNumber}` : ''}
      </td>
      <td>
        {item.labName}
        {item.labPhone && <small className="muted"> · {item.labPhone}</small>}
      </td>
      <td>{statusLabels[item.status]}</td>
      <td>
        {DateTime.fromISO(item.dueBack, { zone: timezone }).toLocaleString(DateTime.DATE_MED)}
      </td>
      <td>
        {item.fittingStart ? date(item.fittingStart) : <span className="muted">Not booked</span>}
      </td>
      <td>
        {item.risk ? (
          <span className="risk-chip">{item.risk}</span>
        ) : (
          <small className="muted">{item.next}</small>
        )}
      </td>
      <td className="inline-actions">
        {actionsFor(item.status).map(({ action, label }) => (
          <button
            key={action}
            className={action === 'cancel' ? 'link-button' : 'secondary-button'}
            disabled={act.isPending}
            onClick={() => {
              if (
                action !== 'cancel' ||
                window.confirm(`Cancel the lab case for ${item.patientName}?`)
              ) {
                act.mutate({ item, action });
              }
            }}
          >
            {label}
          </button>
        ))}
      </td>
    </tr>
  );

  return (
    <section className="panel" aria-label="Outside lab cases">
      <div className="section-heading">
        <h2>Outside lab cases</h2>
        <small className="muted">
          {cases.data.length} open{atRisk.length ? ` · ${atRisk.length} at risk` : ''}
        </small>
      </div>
      {act.isError && (
        <p className="error" role="alert">
          {act.error.message}
        </p>
      )}
      {cases.data.length === 0 ? (
        <p className="muted">
          No open lab cases. Choosing the outside lab in a case presentation adds one here.
        </p>
      ) : (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Patient</th>
                <th>Work</th>
                <th>Lab</th>
                <th>Status</th>
                <th>Due back</th>
                <th>Fitting</th>
                <th>Next</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {atRisk.map(row)}
              {rest.map(row)}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
