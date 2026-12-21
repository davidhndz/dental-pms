import { useQuery } from '@tanstack/react-query';
import { getPatientSummary } from './workday-api';
import { practiceFormat } from '../../lib/practice-time';

const money = (value: string) =>
  Number(value).toLocaleString(undefined, { style: 'currency', currency: 'USD' });
const when = (value: string) =>
  new Date(value).toLocaleDateString(undefined, {
    month: 'short',
    day: 'numeric',
    year: 'numeric',
  });

/** Everything staff ask first about a patient, in one line under the name. */
export function PatientSummaryBar({ patientId }: { patientId: string }) {
  const summary = useQuery({
    queryKey: ['patient-summary', patientId],
    queryFn: ({ signal }) => getPatientSummary(patientId, signal),
  });
  if (!summary.data) return null;
  const item = summary.data;
  return (
    <dl className="summary-bar" aria-label="Patient summary">
      <div>
        <dt>Age</dt>
        <dd>{item.age}</dd>
      </div>
      <div className={item.activeAlerts ? 'summary-alert' : ''}>
        <dt>Alerts</dt>
        <dd title={item.alertTexts?.join('\n')}>
          {item.activeAlerts === 0
            ? 'None'
            : (item.alertTexts?.join(', ') ?? `${item.activeAlerts} (clinical staff only)`)}
        </dd>
      </div>
      <div>
        <dt>Next visit</dt>
        <dd>
          {item.nextVisit
            ? `${practiceFormat(item.nextVisit.start, { month: 'short', day: 'numeric', year: 'numeric' })} · ${item.nextVisit.type}`
            : 'None booked'}
        </dd>
      </div>
      <div className={item.recallStatus === 'Overdue' ? 'summary-alert' : ''}>
        <dt>Recall</dt>
        <dd>
          {item.recallDue ? `${item.recallStatus}, due ${when(`${item.recallDue}T12:00:00`)}` : '—'}
        </dd>
      </div>
      <div>
        <dt>Insurance</dt>
        <dd>{item.insurance.length ? item.insurance.join(', ') : 'Self-pay'}</dd>
      </div>
      {item.balance && (
        <div className={item.balance.overdue ? 'summary-alert' : ''}>
          <dt>Owes</dt>
          <dd>
            {money(item.balance.patientOwes)}
            {Number(item.balance.insuranceExpected) > 0 &&
              ` + ${money(item.balance.insuranceExpected)} from insurance`}
          </dd>
        </div>
      )}
      <div>
        <dt>Open treatment</dt>
        <dd>
          {item.openTreatmentCount === 0
            ? 'None'
            : `${item.openTreatmentCount} · ${money(item.openTreatmentTotal)}`}
          {item.casesInProgress > 0 && ` · ${item.casesInProgress} in production`}
        </dd>
      </div>
    </dl>
  );
}
