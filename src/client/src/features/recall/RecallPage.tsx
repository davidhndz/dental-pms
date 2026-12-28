import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router';
import { loadRecallList, recallBookingLink, recallKeys } from './recall-api';
import { practiceDate } from '../../lib/practice-time';

/** Who is due back, oldest first, with one click to book. Patients with a visit booked drop off the list. */
export function RecallPage() {
  const [days, setDays] = useState(30);
  const [booked, setBooked] = useState(false);
  const list = useQuery({
    queryKey: recallKeys.list(days, booked),
    queryFn: ({ signal }) => loadRecallList(days, booked, signal),
  });

  return (
    <main className="workspace-content">
      <section className="surface form-surface">
        <div className="section-heading">
          <div>
            <h1>Recall</h1>
            <p className="muted">
              Patients overdue or due soon for a cleaning, X-rays or other regular visits.
            </p>
          </div>
          <div className="inline-actions">
            <label className="inline-field">
              Due within{' '}
              <select value={days} onChange={(event) => setDays(Number(event.target.value))}>
                {[0, 14, 30, 60, 90].map((value) => (
                  <option key={value} value={value}>
                    {value === 0 ? 'Overdue only' : `${value} days`}
                  </option>
                ))}
              </select>
            </label>
            <label className="inline-field">
              <input
                type="checkbox"
                checked={booked}
                onChange={(event) => setBooked(event.target.checked)}
              />{' '}
              Show booked
            </label>
          </div>
        </div>
        {list.isPending && <p role="status">Loading the recall list…</p>}
        {list.isError && (
          <p className="error" role="alert">
            Unable to load the recall list.
          </p>
        )}
        {list.data?.length === 0 && <p className="muted">Nobody is due in this window.</p>}
        {!!list.data?.length && (
          <div className="table-scroll">
            <table>
              <thead>
                <tr>
                  <th scope="col">Patient</th>
                  <th scope="col">Recall</th>
                  <th scope="col">Due</th>
                  <th scope="col">Last done</th>
                  <th scope="col">Phone</th>
                  <th scope="col">Next step</th>
                </tr>
              </thead>
              <tbody>
                {list.data.map((row) => (
                  <tr key={`${row.patientId}-${row.recallTypeId}`}>
                    <th scope="row">
                      <Link to={`/patients/${row.patientId}`}>{row.patientName}</Link>
                    </th>
                    <td>{row.recallName}</td>
                    <td>
                      <span
                        className={`recall-status ${row.status.toLowerCase().replace(' ', '-')}`}
                      >
                        {row.status}
                      </span>{' '}
                      {row.dueOn}
                      {row.daysOverdue > 0 && (
                        <span className="muted"> · {row.daysOverdue} days late</span>
                      )}
                    </td>
                    <td>{row.lastDoneOn ?? '—'}</td>
                    <td>{row.phone ?? '—'}</td>
                    <td>
                      {row.nextVisit ? (
                        <span className="muted">
                          Booked {practiceDate(row.nextVisit.start)} · {row.nextVisit.type}
                        </span>
                      ) : (
                        <Link
                          className="text-button"
                          to={recallBookingLink(row.patientId, row.appointmentTypeId, row.dueOn)}
                        >
                          Book visit
                        </Link>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </main>
  );
}
