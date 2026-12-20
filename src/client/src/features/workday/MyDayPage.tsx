import { useQuery } from '@tanstack/react-query';
import { CalendarDays, CircleCheck, Search, type LucideIcon } from 'lucide-react';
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
          {data.tasks.length === 0 && (
            <EmptyPanel
              icon={CircleCheck}
              title="All caught up"
              detail="Nothing needs you right now. New tasks appear here as the day goes on."
              tone="good"
            />
          )}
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
          {data.visits.length === 0 && (
            <EmptyPanel
              icon={CalendarDays}
              title="No visits today"
              detail={
                data.treating
                  ? 'You have no patients booked today. Your next visits show on the schedule.'
                  : 'Nobody is booked today. Open the schedule to look ahead or book a patient.'
              }
              actions={[
                { to: '/schedule', label: 'Open schedule', icon: CalendarDays },
                { to: '/patients', label: 'Find a patient', icon: Search },
              ]}
            />
          )}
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

/** A friendly empty panel: an icon, one line on what this space is for, and where to go next. */
function EmptyPanel({
  icon: Icon,
  title,
  detail,
  tone,
  actions = [],
}: {
  icon: LucideIcon;
  title: string;
  detail: string;
  tone?: 'good';
  actions?: { to: string; label: string; icon: LucideIcon }[];
}) {
  return (
    <div className={`today-empty${tone ? ` ${tone}` : ''}`}>
      <span className="today-empty-icon" aria-hidden="true">
        <Icon size={22} strokeWidth={1.8} />
      </span>
      <div>
        <strong>{title}</strong>
        <p>{detail}</p>
        {actions.length > 0 && (
          <div className="today-empty-actions">
            {actions.map(({ to, label, icon: ActionIcon }) => (
              <Link key={to} to={to} className="secondary-button">
                <ActionIcon size={15} aria-hidden="true" />
                {label}
              </Link>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
