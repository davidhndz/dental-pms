import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router';
import { listUnscheduled, treatmentBookingLink, treatmentKeys } from './treatment-api';

export function TreatmentWorklistPage() {
  const [page, setPage] = useState(1);
  const list = useQuery({
    queryKey: [...treatmentKeys.worklist, page],
    queryFn: ({ signal }) => listUnscheduled(signal, page),
  });

  return (
    <main className="workspace-content">
      <div className="page-heading">
        <div>
          <h1>Treatment worklist</h1>
          <p className="muted">Accepted treatment awaiting an appointment.</p>
        </div>
      </div>
      <section className="surface" aria-label="Accepted unscheduled treatment">
        {list.isPending && (
          <p className="table-message" role="status">
            Loading accepted treatment…
          </p>
        )}
        {list.isError && (
          <div className="table-message">
            <p className="error" role="alert">
              Unable to load the worklist.
            </p>
            <button className="secondary-button" onClick={() => void list.refetch()}>
              Try again
            </button>
          </div>
        )}
        {list.data &&
          (list.data.items.length === 0 ? (
            <p className="table-message">No accepted treatment is waiting for an appointment.</p>
          ) : (
            <div className="table-scroll">
              <table>
                <thead>
                  <tr>
                    <th scope="col">Patient</th>
                    <th scope="col">Procedure</th>
                    <th scope="col">Estimated duration</th>
                    <th scope="col">Action</th>
                  </tr>
                </thead>
                <tbody>
                  {list.data.items.map((item) => (
                    <tr key={item.id}>
                      <td>
                        <Link className="table-link" to={`/patients/${item.patientId}`}>
                          {item.patientName}
                        </Link>
                      </td>
                      <td>{item.procedureName}</td>
                      <td>{item.durationMinutes} min</td>
                      <td>
                        <Link
                          className="secondary-button"
                          to={treatmentBookingLink(item.patientId, item)}
                        >
                          Schedule treatment
                        </Link>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ))}
        {(page > 1 || list.data?.hasMore) && (
          <div className="pagination">
            <button
              className="secondary-button"
              onClick={() => setPage(page - 1)}
              disabled={page === 1}
            >
              Previous
            </button>
            <button
              className="secondary-button"
              onClick={() => setPage(page + 1)}
              disabled={!list.data?.hasMore}
            >
              Next
            </button>
          </div>
        )}
      </section>
    </main>
  );
}
