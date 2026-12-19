import { useSearchParams } from 'react-router';
import { ClaimsPage } from '../claims/ClaimsPage';
import { AgingReport, PracticeReports } from '../dashboard/PracticeReports';

const tabs = [
  { key: 'claims', label: 'Claims' },
  { key: 'accounts', label: 'Accounts' },
  { key: 'reports', label: 'Reports' },
] as const;
type Tab = (typeof tabs)[number]['key'];

/** Everything about money in one place: insurance claims, who owes what, and the practice's numbers. */
export function BillingPage() {
  const [params, setParams] = useSearchParams();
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
      {tab === 'reports' && <PracticeReports />}
    </main>
  );
}
