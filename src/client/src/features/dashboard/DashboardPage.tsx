import { useQuery } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { Link, useSearchParams } from 'react-router';
import { AccountSummary } from '../billing/AccountPanel';
import { accountKeys, loadAging } from '../billing/account-api';
import { usd } from '../billing/ledger-api';
import { displayTime, statusLabel } from '../scheduling/schedule-time';
import { treatmentBookingLink } from '../treatments/treatment-api';
import { getDashboard, type DashboardFinance, type DashboardVisitList } from './dashboard-api';

export function DashboardPage() {
  const [params, setParams] = useSearchParams();
  const date = params.get('date') ?? undefined;
  const query = useQuery({
    queryKey: ['dashboard', date],
    queryFn: ({ signal }) => getDashboard(date, signal),
    refetchInterval: 30_000,
  });
  const data = query.data;

  function chooseDate(value: string) {
    if (value) setParams({ date: value });
  }

  return (
    <main className="workspace-content dashboard">
      <div className="page-heading">
        <div>
          <h1>Dashboard</h1>
          {data && <p className="muted">{data.timezone}</p>}
        </div>
        <div className="inline-actions">
          {data && (
            <button className="secondary-button" onClick={() => setParams({})} disabled={!date}>
              Today
            </button>
          )}
          <label className="schedule-date">
            Practice date
            <input
              type="date"
              value={date ?? data?.date ?? ''}
              onChange={(event) => chooseDate(event.target.value)}
            />
          </label>
        </div>
      </div>
      {query.isPending && <p role="status">Loading dashboard…</p>}
      {query.isError && (
        <p className="error" role="alert">
          Unable to load dashboard data.{' '}
          <button className="text-button" onClick={() => void query.refetch()}>
            Try again
          </button>
        </p>
      )}
      {data && (
        <>
          <div className="dashboard-summary" aria-label="Practice summary">
            <Metric label="Appointments" value={String(data.scheduled.count)} />
            {data.date === data.today && (
              <>
                <Metric label="Waiting" value={String(data.waiting.count)} />
                <Metric label="In treatment" value={String(data.inTreatment.count)} />
              </>
            )}
            <Metric label="Completed visits" value={String(data.completed.count)} />
          </div>
          <div className="dashboard-columns">
            <VisitSummary
              title="Schedule"
              data={data.scheduled}
              timezone={data.timezone}
              date={data.date}
            />
            <div className="dashboard-stack">
              {data.date === data.today && (
                <>
                  <VisitSummary
                    title="Waiting queue"
                    data={data.waiting}
                    timezone={data.timezone}
                    date={data.date}
                  />
                  <VisitSummary
                    title="In treatment"
                    data={data.inTreatment}
                    timezone={data.timezone}
                    date={data.date}
                  />
                </>
              )}
              <VisitSummary
                title="Completed visits"
                data={data.completed}
                timezone={data.timezone}
                date={data.date}
              />
            </div>
          </div>
          <section className="surface form-surface">
            <div className="section-heading">
              <h2>Accepted treatment awaiting an appointment</h2>
              <Link className="text-button" to="/treatments">
                View worklist ({data.unscheduledCount})
              </Link>
            </div>
            {data.unscheduled.length ? (
              <ul className="record-list">
                {data.unscheduled.map((item) => (
                  <li key={item.id}>
                    <div className="section-heading">
                      <div>
                        <Link className="text-button" to={`/patients/${item.patientId}`}>
                          {item.patientName}
                        </Link>
                        <span className="record-reference">
                          {item.procedureName} · {item.durationMinutes} min
                        </span>
                      </div>
                      <Link
                        className="secondary-button"
                        to={treatmentBookingLink(item.patientId, item)}
                      >
                        Schedule treatment
                      </Link>
                    </div>
                  </li>
                ))}
              </ul>
            ) : (
              <p className="muted">No accepted treatment is awaiting booking.</p>
            )}
          </section>
          {data.financial && <FinancialReport financial={data.financial} />}
        </>
      )}
    </main>
  );
}

function Metric({ label, value }: { label: string; value: string }) {
  return (
    <div className="surface dashboard-metric">
      <span>{label}</span>
      <strong>{value}</strong>
    </div>
  );
}

function VisitSummary({
  title,
  data,
  timezone,
  date,
}: {
  title: string;
  data: DashboardVisitList;
  timezone: string;
  date: string;
}) {
  return (
    <section className="surface form-surface">
      <div className="section-heading">
        <h2>{title}</h2>
        <Link className="text-button" to={`/schedule?date=${date}`}>
          Open schedule
        </Link>
      </div>
      {!data.items.length && <p className="muted">No visits to show.</p>}
      <ul className="record-list">
        {data.items.map((item) => {
          const scheduledDate =
            DateTime.fromISO(item.scheduledStart, { zone: timezone }).toISODate() ?? date;
          const displayAt =
            title === 'Completed visits'
              ? item.actualEnd
              : title === 'Waiting queue'
                ? item.actualArrival
                : title === 'In treatment'
                  ? item.actualStart
                  : item.scheduledStart;
          return (
            <li key={item.id}>
              <div className="section-heading">
                <Link
                  className="text-button"
                  to={`/schedule?${new URLSearchParams({ date: scheduledDate, visit: item.id })}`}
                >
                  {item.patientName}
                </Link>
                <span className="status-active">{statusLabel[item.status]}</span>
              </div>
              <span className="record-reference">
                {displayTime(displayAt ?? item.scheduledStart, timezone)} · {item.provider} ·{' '}
                {item.operatory}
              </span>
            </li>
          );
        })}
      </ul>
      {data.count > data.items.length && (
        <p className="muted">
          Showing {data.items.length} of {data.count} visits.
        </p>
      )}
    </section>
  );
}

function FinancialReport({ financial }: { financial: DashboardFinance }) {
  const max = Math.max(
    1,
    ...financial.trend.flatMap((day) => [
      Math.abs(Number(day.production)),
      Math.abs(Number(day.collections)),
    ]),
  );
  return (
    <section className="dashboard-financial" aria-label="Practice financial report">
      <h2>Practice financials</h2>
      <div className="dashboard-summary">
        <Metric label="Daily production" value={usd(financial.production)} />
        <Metric label="Daily net collections" value={usd(financial.collections)} />
        <Metric label="Current outstanding balances" value={usd(financial.outstanding)} />
      </div>
      <div className="surface form-surface">
        <h3>Production and collections over seven days</h3>
        <div className="table-scroll">
          <table className="dashboard-report">
            <thead>
              <tr>
                <th scope="col">Date</th>
                <th scope="col">Production</th>
                <th scope="col">Net collections</th>
              </tr>
            </thead>
            <tbody>
              {financial.trend.map((day) => (
                <tr key={day.date}>
                  <th scope="row">
                    {DateTime.fromISO(day.date).toLocaleString(DateTime.DATE_MED)}
                  </th>
                  <td>
                    <MoneyBar value={day.production} max={max} kind="production" />
                  </td>
                  <td>
                    <MoneyBar value={day.collections} max={max} kind="collections" />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
      <AgingReport />
    </section>
  );
}

function AgingReport() {
  const aging = useQuery({
    queryKey: accountKeys.aging,
    queryFn: ({ signal }) => loadAging(signal),
  });
  if (!aging.data) return null;
  const { totals, accounts } = aging.data;
  return (
    <div className="surface form-surface">
      <h3>Accounts receivable by age</h3>
      <AccountSummary account={totals} />
      {accounts.length > 0 && (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th scope="col">Account</th>
                <th scope="col">Patient owes</th>
                <th scope="col">Over 60 days</th>
                <th scope="col">Insurance expected</th>
              </tr>
            </thead>
            <tbody>
              {accounts.slice(0, 8).map((item) => (
                <tr key={item.guarantorId}>
                  <th scope="row">
                    <Link to={`/patients/${item.guarantorId}?tab=billing`}>
                      {item.guarantorName}
                    </Link>
                    {item.members > 1 && <span className="muted"> · family of {item.members}</span>}
                  </th>
                  <td>{usd(item.account.patientPortion)}</td>
                  <td>
                    {usd(
                      (Number(item.account.days61To90) + Number(item.account.over90)).toFixed(2),
                    )}
                  </td>
                  <td>{usd(item.account.insurancePending)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

function MoneyBar({
  value,
  max,
  kind,
}: {
  value: string;
  max: number;
  kind: 'production' | 'collections';
}) {
  const amount = Number(value);
  const width = (50 * Math.abs(amount)) / max;
  return (
    <div className="dashboard-money">
      <span>{usd(value)}</span>
      <span className="dashboard-track" aria-hidden="true">
        <span
          className={`dashboard-bar ${kind}`}
          style={{ width: `${width}%`, left: `${amount < 0 ? 50 - width : 50}%` }}
        />
      </span>
    </div>
  );
}
