import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router';
import { formatMoney, getFollowUp, reportKeys } from './report-api';

/** The patients behind each number, with the next thing to do for each. */
export function FollowUpLists() {
  const lists = useQuery({
    queryKey: reportKeys.followUp,
    queryFn: ({ signal }) => getFollowUp(signal),
  });
  const [open, setOpen] = useState<string | null>(null);
  if (lists.isPending) return <p role="status">Loading follow-up lists…</p>;
  if (lists.isError) return <p role="alert">Unable to load follow-up lists.</p>;
  const chosen = lists.data.find((item) => item.key === open);

  return (
    <section aria-label="Follow-up lists">
      <h2>Follow up</h2>
      <div className="follow-up-grid">
        {lists.data.map((list) => (
          <button
            key={list.key}
            aria-pressed={open === list.key}
            title={list.why}
            onClick={() => setOpen(open === list.key ? null : list.key)}
          >
            <small>{list.title}</small>
            <strong>{list.count}</strong>
            {list.amount !== null && list.amount > 0 && (
              <small className="muted">{formatMoney(list.amount)}</small>
            )}
          </button>
        ))}
      </div>
      {chosen && (
        <div className="surface form-surface">
          <p className="muted">{chosen.why}</p>
          {chosen.rows.length === 0 ? (
            <p className="muted">Nobody on this list.</p>
          ) : (
            <div className="table-scroll">
              <table aria-label={chosen.title}>
                <thead>
                  <tr>
                    <th>Patient</th>
                    <th>What</th>
                    <th>Detail</th>
                    <th />
                  </tr>
                </thead>
                <tbody>
                  {chosen.rows.map((row, index) => (
                    <tr key={`${row.patientId}-${index}`}>
                      <td>
                        {row.patientId ? (
                          <Link to={`/patients/${row.patientId}`}>{row.patientName}</Link>
                        ) : (
                          '—'
                        )}
                      </td>
                      <td>{row.title}</td>
                      <td>{row.detail}</td>
                      <td>
                        <Link className="secondary-button" to={row.actionLink}>
                          {row.actionLabel}
                        </Link>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {chosen.count > chosen.rows.length && (
            <small className="muted">
              Showing the first {chosen.rows.length} of {chosen.count}.
            </small>
          )}
        </div>
      )}
    </section>
  );
}
