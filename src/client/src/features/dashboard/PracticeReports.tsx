import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { DateTime } from 'luxon';
import { Link } from 'react-router';
import { AccountSummary } from '../billing/AccountPanel';
import { accountKeys, loadAging } from '../billing/account-api';
import { usd } from '../billing/ledger-api';
import { getDashboard, type DashboardFinance } from './dashboard-api';

/** Today's practice numbers, shown at the top of Today for people who see reports. */
export function TodayNumbers() {
  const query = useQuery({
    queryKey: ['dashboard', undefined],
    queryFn: ({ signal }) => getDashboard(undefined, signal),
    refetchInterval: 30_000,
  });
  const data = query.data;
  if (!data) return null;
  return (
    <div className="dashboard-summary today-numbers" aria-label="Practice today">
      <Metric label="Visits" value={String(data.scheduled.count)} />
      <Metric label="Waiting" value={String(data.waiting.count)} />
      <Metric label="In chair" value={String(data.inTreatment.count)} />
      <Metric label="Done" value={String(data.completed.count)} />
      {data.financial && (
        <Metric label="Production so far" value={usd(data.financial.production)} />
      )}
      {data.financial && <Metric label="Collected" value={usd(data.financial.collections)} />}
    </div>
  );
}

/** Practice financials and receivables for any day, on the Billing page's Reports tab. */
export function PracticeReports() {
  const [date, setDate] = useState<string | undefined>();
  const query = useQuery({
    queryKey: ['dashboard', date],
    queryFn: ({ signal }) => getDashboard(date, signal),
  });
  const data = query.data;
  return (
    <>
      <div className="inline-actions report-date">
        <label className="schedule-date">
          Report date
          <input
            type="date"
            value={date ?? data?.date ?? ''}
            onChange={(event) => setDate(event.target.value || undefined)}
          />
        </label>
        {date && (
          <button className="secondary-button" onClick={() => setDate(undefined)}>
            Today
          </button>
        )}
      </div>
      {query.isPending && <p role="status">Loading reports…</p>}
      {query.isError && (
        <p className="error" role="alert">
          Unable to load reports.
        </p>
      )}
      {data && !data.financial && (
        <p className="muted">Reports are for administrators and office managers.</p>
      )}
      {data?.financial && <FinancialReport financial={data.financial} />}
    </>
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
    </section>
  );
}

/** Who owes what, grouped by account holder and age, on the Billing page's Accounts tab. */
export function AgingReport() {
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
              {accounts.map((item) => (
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
