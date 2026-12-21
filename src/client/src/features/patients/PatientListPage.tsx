import { useQuery } from '@tanstack/react-query';
import { Plus, Search } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { Link } from 'react-router';
import { searchPatients } from './patient-api';
import { calendarDate } from '../../lib/practice-time';

export function PatientListPage() {
  const [input, setInput] = useState('');
  const [search, setSearch] = useState('');
  const [includeInactive, setIncludeInactive] = useState(false);
  const [page, setPage] = useState(1);
  const patients = useQuery({
    queryKey: ['patients', { search, includeInactive, page }],
    queryFn: ({ signal }) => searchPatients(search, includeInactive, page, signal),
  });

  function submitSearch(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSearch(input.trim());
    setPage(1);
  }

  return (
    <main className="workspace-content">
      <div className="page-heading">
        <h1>Patients</h1>
        <Link className="primary-button" to="/patients/new">
          <Plus size={19} aria-hidden="true" /> Register patient
        </Link>
      </div>
      <section className="surface" aria-label="Patient directory">
        <form className="patient-search" onSubmit={submitSearch}>
          <label htmlFor="patient-search">Search by name or patient ID</label>
          <div className="inline-actions">
            <input
              id="patient-search"
              type="search"
              maxLength={100}
              value={input}
              onChange={(event) => setInput(event.target.value)}
            />
            <button className="secondary-button" type="submit">
              <Search size={17} aria-hidden="true" /> Search
            </button>
            {search && (
              <button
                className="secondary-button"
                type="button"
                onClick={() => {
                  setInput('');
                  setSearch('');
                  setPage(1);
                }}
              >
                Clear
              </button>
            )}
          </div>
          <label className="checkbox">
            <input
              type="checkbox"
              checked={includeInactive}
              onChange={(event) => {
                setIncludeInactive(event.target.checked);
                setPage(1);
              }}
            />{' '}
            Include inactive patients
          </label>
        </form>
        {patients.isPending && (
          <p className="table-message" role="status">
            Loading patients…
          </p>
        )}
        {patients.isError && (
          <div className="table-message">
            <p className="error" role="alert">
              Unable to load patients.
            </p>
            <button className="secondary-button" onClick={() => void patients.refetch()}>
              Try again
            </button>
          </div>
        )}
        {patients.data &&
          (patients.data.items.length === 0 ? (
            <p className="table-message" role="status">
              {search ? 'No patients match your search.' : 'No patients to display.'}
            </p>
          ) : (
            <>
              <div className="table-scroll">
                <table>
                  <thead>
                    <tr>
                      <th scope="col">Patient</th>
                      <th scope="col">Date of birth</th>
                      <th scope="col">Phone</th>
                      <th scope="col">Primary provider</th>
                      <th scope="col">Status</th>
                    </tr>
                  </thead>
                  <tbody>
                    {patients.data.items.map((patient) => (
                      <tr key={patient.id}>
                        <td>
                          <Link className="table-link" to={`/patients/${patient.id}`}>
                            {patient.firstName} {patient.lastName}
                          </Link>
                          <span className="record-reference">{patient.patientNumber}</span>
                        </td>
                        <td>{calendarDate(patient.birthDate)}</td>
                        <td>{patient.phone ?? '—'}</td>
                        <td>{patient.primaryProviderName ?? '—'}</td>
                        <td>
                          <span className={patient.active ? 'status-active' : 'status-inactive'}>
                            {patient.active ? 'Active' : 'Inactive'}
                          </span>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <div className="pagination">
                <span className="muted">
                  {patients.data.total} {patients.data.total === 1 ? 'patient' : 'patients'}
                </span>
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
                  disabled={page * patients.data.pageSize >= patients.data.total}
                >
                  Next
                </button>
              </div>
            </>
          ))}
      </section>
    </main>
  );
}
