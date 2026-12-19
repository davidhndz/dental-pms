import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router';
import { getMyDay } from './workday-api';
import { can, loadSession, STAFF_SESSION_KEY } from '../auth/staff-session';
import { TodayNumbers } from '../dashboard/PracticeReports';

const time = (value: string) =>
  new Date(value).toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
const statusLabels: Record<string, string> = {
  Scheduled: 'Booked',
  CheckedIn: 'Here',
  InTreatment: 'In chair',
  Completed: 'Ready to check out',
  CheckedOut: 'Done',
  NoShow: 'No-show',
};

/**
 * Today: the landing page. Who is coming in, what is waiting on the person signed in, and, for people who see
 * reports, the practice's numbers so far.
 */
export function MyDayPage() {
  const session = useQuery({
    queryKey: STAFF_SESSION_KEY,
    queryFn: ({ signal }) => loadSession(signal),
  });
  const day = useQuery({
    queryKey: ['my-day'],
    queryFn: ({ signal }) => getMyDay(signal),
    refetchInterval: 60_000,
  });
  if (day.isPending)
    return (
      <p className="workspace-content" role="status">
        Loading your day…
      </p>
    );
  if (day.isError)
    return (
      <p className="workspace-content error" role="alert">
        Unable to load your day.
      </p>
    );
  const data = day.data;
  const left = data.visits.filter((item) => !['CheckedOut', 'NoShow'].includes(item.status)).length;
  return (
    <main className="workspace-content my-day">
      <div className="page-heading">
        <div>
          <h1>{data.greeting}</h1>
          <p className="muted">
            {new Date(`${data.date}T12:00:00`).toLocaleDateString(undefined, {
              weekday: 'long',
              month: 'long',
              day: 'numeric',
            })}{' '}
            · {data.visits.length} {data.treating ? 'patients for you' : 'visits'} today, {left}{' '}
            still to go
          </p>
        </div>
      </div>
      {session.data && can(session.data, 'ViewReports') && <TodayNumbers />}
      <div className="my-day-grid">
        <section className="surface" aria-labelledby="todo-heading">
          <h2 id="todo-heading">Needs you</h2>
          {data.tasks.length === 0 && <p className="muted">Nothing waiting. Nice.</p>}
          <ul className="task-list">
            {data.tasks.map((task, index) => (
              <li key={`${task.kind}-${index}`} className={`task task-${task.kind}`}>
                <Link to={task.link}>
                  <strong>{task.title}</strong>
                  <span>{task.detail}</span>
                </Link>
              </li>
            ))}
          </ul>
        </section>
        <section className="surface" aria-labelledby="visits-heading">
          <h2 id="visits-heading">Today</h2>
          {data.visits.length === 0 && <p className="muted">No visits today.</p>}
          <ol className="day-list">
            {data.visits.map((visit) => (
              <li key={visit.id} className={`day-visit status-${visit.status}`}>
                <span className="day-time">{time(visit.start)}</span>
                <Link to={`/patients/${visit.patientId}`} className="day-patient">
                  <strong>{visit.patientName}</strong>
                  <span>
                    {visit.examForMe ? `Exam in ${visit.type}` : visit.type} · {visit.operatory}
                    {!data.treating && ` · ${visit.provider}`}
                  </span>
                </Link>
                {visit.activeAlerts > 0 && (
                  <span className="day-flag" title="Has active medical alerts">
                    {visit.activeAlerts} alert{visit.activeAlerts === 1 ? '' : 's'}
                  </span>
                )}
                <span className="day-status">{statusLabels[visit.status] ?? visit.status}</span>
              </li>
            ))}
          </ol>
        </section>
      </div>
    </main>
  );
}
