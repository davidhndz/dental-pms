import { useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router';
import { can, loadSession, STAFF_SESSION_KEY } from '../auth/staff-session';
import { ClaimsPage } from '../claims/ClaimsPage';
import { AgingReport, PracticeReports } from '../dashboard/PracticeReports';
import { CloseDayPanel } from '../reports/CloseDayPanel';
import { FollowUpLists } from '../reports/FollowUpLists';

const tabs = [
  { key: 'claims', label: 'Claims' },
  { key: 'accounts', label: 'Accounts' },
  { key: 'reports', label: 'Reports' },
  { key: 'close', label: 'Close the day' },
] as const;
type Tab = (typeof tabs)[number]['key'];

/** Everything about money in one place: insurance claims, who owes what, and the practice's numbers. */
export function BillingPage() {
  const [params, setParams] = useSearchParams();
  const session = useQuery({
    queryKey: STAFF_SESSION_KEY,
    queryFn: ({ signal }) => loadSession(signal),
  });
  const reports = can(session.data, 'ViewReports');
  const tab: Tab = tabs.some((item) => item.key === params.get('tab'))
    ? (params.get('tab') as Tab)
    : 'claims';
  return (
    <main className="workspace-content">
      <div className="page-heading">
        <h1>Billing</h1>
      </div>
      <nav className="workspace-tabs" aria-label="Billing sections">
        {tabs.map((item) => (
          <button
            key={item.key}
            className={tab === item.key ? 'selected' : ''}
            aria-pressed={tab === item.key}
            onClick={() => setParams(item.key === 'claims' ? {} : { tab: item.key })}
          >
            {item.label}
          </button>
        ))}
      </nav>
      {tab === 'claims' && <ClaimsPage />}
      {tab === 'accounts' && <AgingReport />}
      {tab === 'reports' && (
        <>
          {reports && <FollowUpLists />}
          <PracticeReports />
        </>
      )}
      {tab === 'close' && <CloseDayPanel />}
    </main>
  );
}
