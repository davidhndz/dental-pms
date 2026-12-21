import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { z } from 'zod';
import { getJson } from '../../lib/http';
import { practiceDateTime } from '../../lib/practice-time';

const page = z.object({
  items: z.array(
    z.object({
      id: z.number(),
      at: z.string(),
      staffId: z.uuid(),
      staffName: z.string(),
      action: z.string(),
      method: z.string(),
      route: z.string(),
      description: z.string(),
      patientId: z.uuid().nullable(),
      patientName: z.string().nullable(),
      recordId: z.uuid().nullable(),
      status: z.number(),
    }),
  ),
  hasMore: z.boolean(),
});

/** Who opened or changed what, newest first. Filter by patient (from the patient page), action and date. */
/** The audit log page; embedded inside Settings it drops the page wrapper and uses a smaller heading. */
export function AuditPage({ embedded = false }: { embedded?: boolean }) {
  const Wrapper = embedded ? 'section' : 'main';
  const Heading = embedded ? 'h2' : 'h1';
  const [params, setParams] = useSearchParams();
  const patientId = params.get('patient') ?? '';
  const [action, setAction] = useState('');
  const [day, setDay] = useState('');
  const [pageNumber, setPage] = useState(1);
  const query = new URLSearchParams({ page: String(pageNumber) });
  if (patientId) query.set('patientId', patientId);
  if (action) query.set('action', action);
  if (day) {
    query.set('from', new Date(`${day}T00:00:00`).toISOString());
    query.set('to', new Date(new Date(`${day}T00:00:00`).getTime() + 86_400_000).toISOString());
  }
  const audit = useQuery({
    queryKey: ['audit', query.toString()],
    queryFn: ({ signal }) => getJson(`/audit?${query}`, page, signal),
  });
  const named = audit.data?.items.find((item) => item.patientId === patientId)?.patientName;

  return (
    <Wrapper className={embedded ? 'audit-embedded' : 'workspace-content'}>
      <section className="surface form-surface">
        <div className="section-heading">
          <div>
            <Heading>Audit log</Heading>
            <p className="muted">
              Every change, and every time a patient&apos;s record was opened. Entries cannot be
              edited or deleted.
            </p>
          </div>
          <div className="inline-actions">
            <label className="inline-field">
              Action{' '}
              <select
                value={action}
                onChange={(event) => {
                  setAction(event.target.value);
                  setPage(1);
                }}
              >
                <option value="">All</option>
                <option value="Read">Viewed</option>
                <option value="Change">Changed</option>
              </select>
            </label>
            <label className="inline-field">
              Day{' '}
              <input
                type="date"
                value={day}
                onChange={(event) => {
                  setDay(event.target.value);
                  setPage(1);
                }}
              />
            </label>
          </div>
        </div>
        {patientId && (
          <p>
            Showing one patient{named ? `: ${named}` : ''}.{' '}
            <button className="text-button" onClick={() => setParams({})}>
              Show everyone
            </button>
          </p>
        )}
        {audit.isPending && <p role="status">Loading the audit log…</p>}
        {audit.isError && (
          <p className="error" role="alert">
            Unable to load the audit log.
          </p>
        )}
        {audit.data?.items.length === 0 && <p className="muted">No entries match.</p>}
        {!!audit.data?.items.length && (
          <div className="table-scroll">
            <table>
              <thead>
                <tr>
                  <th scope="col">When</th>
                  <th scope="col">Staff</th>
                  <th scope="col">What</th>
                  <th scope="col">Patient</th>
                  <th scope="col">Result</th>
                </tr>
              </thead>
              <tbody>
                {audit.data.items.map((item) => (
                  <tr key={item.id}>
                    <td>{practiceDateTime(item.at)}</td>
                    <td>{item.staffName}</td>
                    <td>
                      {item.description}
                      <span className="record-reference">
                        {item.method} {item.route}
                      </span>
                    </td>
                    <td>
                      {item.patientId ? (
                        <Link to={`/audit?patient=${item.patientId}`}>
                          {item.patientName ?? 'Patient'}
                        </Link>
                      ) : (
                        '—'
                      )}
                    </td>
                    <td>
                      {item.status < 400
                        ? 'Done'
                        : item.status === 403
                          ? 'Refused'
                          : `Failed (${item.status})`}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <div className="inline-actions">
          {pageNumber > 1 && (
            <button className="secondary-button" onClick={() => setPage(pageNumber - 1)}>
              Newer
            </button>
          )}
          {audit.data?.hasMore && (
            <button className="secondary-button" onClick={() => setPage(pageNumber + 1)}>
              Older
            </button>
          )}
        </div>
      </section>
    </Wrapper>
  );
}
