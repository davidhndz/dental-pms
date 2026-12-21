import { PerioPanel } from '../perio/PerioChart';
import { XrayPanel } from '../imaging/XrayPanel';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ShieldAlert } from 'lucide-react';
import { useState } from 'react';
import { Link, useParams, useSearchParams } from 'react-router';
import { ApiError } from '../../lib/http';
import { can, canRecordPayments, loadSession, STAFF_SESSION_KEY } from '../auth/staff-session';
import { VisitNotesPanel } from '../notes/VisitNotesPanel';
import { getLedger, usd } from '../billing/ledger-api';
import { AccountPanel } from '../billing/AccountPanel';
import { LedgerPanel } from '../billing/LedgerPanel';
import { PatientSummaryBar } from '../workday/PatientSummaryBar';
import { IntakeReviewPanel } from '../intake/IntakeReviewPanel';
import { ChartWorkspace, type ChartTreatment } from '../clinical/ChartWorkspace';
import { TreatmentPanel } from '../treatments/TreatmentPanel';
import {
  AppointmentLink,
  PatientAppointments,
  usePatientAppointments,
} from '../scheduling/PatientAppointments';
import { getScheduleOptions } from '../scheduling/schedule-api';
import { InsurancePanel } from '../insurance/InsurancePanel';
import { RecallPanel } from '../recall/RecallPanel';
import { FeeScheduleField } from './FeeScheduleField';
import { MedicalHistoryPanel } from './MedicalHistoryPanel';
import { PatientForm } from './PatientForm';
import { deactivatePatient, getPatient, loadMedicalHistory, type Patient } from './patient-api';
import { calendarDate } from '../../lib/practice-time';

export function PatientProfilePage({ edit = false }: { edit?: boolean }) {
  const { id } = useParams();
  const patient = useQuery({
    queryKey: ['patient', id],
    queryFn: ({ signal }) => getPatient(id ?? '', signal),
    enabled: !!id,
  });

  if (patient.isPending)
    return (
      <main className="workspace-content" role="status">
        Loading patient…
      </main>
    );
  if (patient.isError)
    return (
      <main className="workspace-content">
        <Link className="back-link" to="/patients">
          ← Patients
        </Link>
        <p className="error" role="alert">
          {patient.error instanceof ApiError && patient.error.status === 404
            ? 'Patient record not found.'
            : 'Unable to load this patient.'}
        </p>
        <button className="secondary-button" onClick={() => void patient.refetch()}>
          Try again
        </button>
      </main>
    );
  return edit ? (
    <PatientForm patient={patient.data} key={patient.data.id} />
  ) : (
    <PatientOverview patient={patient.data} key={patient.data.id} />
  );
}

type PatientTab =
  | 'Overview'
  | 'Medical history'
  | 'Appointments'
  | 'Chart'
  | 'Perio'
  | 'X-rays'
  | 'Treatments'
  | 'Notes'
  | 'Billing';
const tabSlugs: Record<PatientTab, string> = {
  Overview: 'overview',
  'Medical history': 'history',
  Appointments: 'appointments',
  Chart: 'chart',
  Perio: 'perio',
  'X-rays': 'xrays',
  Treatments: 'treatments',
  Notes: 'notes',
  Billing: 'billing',
};
function tabFromSlug(slug: string | null): PatientTab {
  if (slug === 'scan') return 'Chart';
  const match = (Object.keys(tabSlugs) as PatientTab[]).find((key) => tabSlugs[key] === slug);
  return match ?? 'Overview';
}

function PatientOverview({ patient }: { patient: Patient }) {
  // The tab lives in the URL, so the back button and shared links keep it.
  const [params, setParams] = useSearchParams();
  const tab = tabFromSlug(params.get('tab'));
  const setTab = (next: PatientTab) =>
    setParams(
      (current) => {
        const updated = new URLSearchParams(current);
        if (next === 'Overview') updated.delete('tab');
        else updated.set('tab', tabSlugs[next]);
        return updated;
      },
      { replace: false },
    );
  const session = useQuery({
    queryKey: STAFF_SESSION_KEY,
    queryFn: ({ signal }) => loadSession(signal),
  });
  const billing = canRecordPayments(session.data);
  const ledger = useQuery({
    queryKey: ['ledger', patient.id, 1],
    queryFn: ({ signal }) => getLedger(patient.id, 1, signal),
    enabled: billing && tab === 'Overview',
  });
  const [source, setSource] = useState<ChartTreatment>();
  const appointments = usePatientAppointments(patient.id);
  const canSchedule = can(session.data, 'ManageAppointments');
  const canChart = can(session.data, 'ClinicalRecords');
  const schedule = useQuery({
    queryKey: ['schedule-options'],
    queryFn: ({ signal }) => getScheduleOptions(signal),
    enabled: canSchedule,
  });
  const [confirming, setConfirming] = useState(false);
  const queryClient = useQueryClient();
  const history = useQuery({
    queryKey: ['medical-history', patient.id, false, 1],
    queryFn: ({ signal }) => loadMedicalHistory(patient.id, false, 1, signal),
  });
  const deactivate = useMutation({
    mutationFn: () => deactivatePatient(patient),
    onSuccess: async () => {
      setConfirming(false);
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['patient', patient.id] }),
        queryClient.invalidateQueries({ queryKey: ['patients'] }),
      ]);
    },
  });
  const fields = [
    ['Date of birth', calendarDate(patient.birthDate)],
    ['Primary provider', patient.primaryProviderName],
    ['Phone', patient.phone],
    ['Email', patient.email],
    ['Responsible party', patient.responsibleParty],
  ];
  const clinical = !!schedule.data?.clinicalProviderId;

  return (
    <main className="workspace-content">
      <Link to="/patients" className="back-link">
        ← Patients
      </Link>
      <div className="patient-sticky">
        <div className="page-heading">
          <div>
            <h1>
              {patient.firstName} {patient.lastName}
            </h1>
            <p className="muted">
              {patient.patientNumber} · {patient.active ? 'Active' : 'Inactive'}
            </p>
          </div>
          <Link className="secondary-button" to={`/patients/${patient.id}/edit`}>
            Edit patient
          </Link>
        </div>
        <PatientSummaryBar patientId={patient.id} />
      </div>
      <IntakeReviewPanel patientId={patient.id} treating={clinical} />
      {history.data && history.data.activeAlertCount > 0 && (
        <aside className="alert-banner" aria-label="Clinical alerts">
          <ShieldAlert aria-hidden="true" size={22} />
          <div>
            <strong>
              {history.data.activeAlertCount} active clinical{' '}
              {history.data.activeAlertCount === 1 ? 'alert' : 'alerts'}
            </strong>
            {history.data.activeAlerts.map((alert) => (
              <p className="record-text" key={alert.id}>
                {alert.text}
              </p>
            ))}
            <button className="text-button" onClick={() => setTab('Medical history')}>
              Open medical history
            </button>
          </div>
        </aside>
      )}
      {history.isError && (
        <p className="error" role="alert">
          Unable to check clinical alerts.
        </p>
      )}
      <nav aria-label="Patient workspace" className="workspace-tabs">
        {(
          [
            'Overview',
            'Medical history',
            'Appointments',
            'Chart',
            'Perio',
            'X-rays',
            'Treatments',
            'Notes',
            'Billing',
          ] as const
        )
          .filter((label) => label !== 'Notes' || clinical)
          .filter((label) => label !== 'Appointments' || canSchedule)
          .filter((label) => !['Chart', 'Treatments'].includes(label) || canSchedule || canChart)
          .filter((label) => label !== 'Perio' || canChart)
          .filter((label) => label !== 'X-rays' || canSchedule || canChart)
          .filter((label) => label !== 'Billing' || billing)
          .map((label) => (
            <button
              key={label}
              className={tab === label ? 'selected' : ''}
              aria-pressed={tab === label}
              onClick={() => {
                setSource(undefined);
                setTab(label);
              }}
            >
              {label === 'Chart' && !clinical ? '3D scan' : label}
            </button>
          ))}
      </nav>
      {tab === 'Medical history' ? (
        <MedicalHistoryPanel patient={patient} />
      ) : tab === 'Appointments' ? (
        <PatientAppointments patientId={patient.id} active={patient.active} />
      ) : tab === 'Chart' ? (
        <ChartWorkspace
          patientId={patient.id}
          birthDate={patient.birthDate}
          active={patient.active}
          clinical={clinical}
          propose={(finding) => {
            setSource(finding);
            setTab('Treatments');
          }}
        />
      ) : tab === 'X-rays' && (canSchedule || canChart) ? (
        <XrayPanel
          patientId={patient.id}
          active={patient.active}
          canMark={canChart}
          notes={clinical ? { canWrite: patient.active } : undefined}
          onShowTooth={
            canChart
              ? (tooth) =>
                  setParams((current) => {
                    const updated = new URLSearchParams(current);
                    updated.set('tab', tabSlugs.Chart);
                    updated.set('tooth', String(tooth));
                    return updated;
                  })
              : undefined
          }
        />
      ) : tab === 'Perio' && canChart ? (
        <PerioPanel
          patientId={patient.id}
          active={patient.active}
          canFinalize={
            !!session.data?.roles.some(
              (role) => role === 'ClinicalProvider' || role === 'Hygienist',
            )
          }
        />
      ) : tab === 'Treatments' ? (
        <TreatmentPanel
          patientId={patient.id}
          active={patient.active}
          clinical={clinical}
          source={source}
        />
      ) : tab === 'Notes' && clinical ? (
        <VisitNotesPanel
          patientId={patient.id}
          appointmentId={params.get('visit') ?? undefined}
          timezone={schedule.data?.timezone ?? 'UTC'}
        />
      ) : tab === 'Billing' && billing ? (
        <>
          <AccountPanel patientId={patient.id} active={patient.active} />
          <LedgerPanel patientId={patient.id} timezone={schedule.data?.timezone} />
        </>
      ) : (
        <section className="surface form-surface">
          <div className="section-heading">
            <h2>Next appointment</h2>
            {patient.active && (
              <Link className="secondary-button" to={`/schedule?patient=${patient.id}`}>
                Book appointment
              </Link>
            )}
          </div>
          {appointments.isPending && <p role="status">Loading next appointment…</p>}
          {appointments.isError && (
            <p className="error" role="alert">
              Unable to check the next appointment.
            </p>
          )}
          {appointments.data &&
            (appointments.data.next && schedule.data ? (
              <AppointmentLink item={appointments.data.next} timezone={schedule.data.timezone} />
            ) : !appointments.data.next ? (
              <p className="muted">No upcoming appointment.</p>
            ) : null)}
          {billing && (
            <>
              <hr className="profile-divider" />
              <div className="section-heading">
                <h2>Account balance</h2>
                <button className="text-button" onClick={() => setTab('Billing')}>
                  View ledger
                </button>
              </div>
              {ledger.data && (
                <p>
                  <strong>{usd(ledger.data.balance)}</strong>
                </p>
              )}
              {ledger.isPending && <p role="status">Loading account balance…</p>}
              {ledger.isError && (
                <p className="error" role="alert">
                  Unable to load the account balance.
                </p>
              )}
            </>
          )}
          <hr className="profile-divider" />
          <h2>Patient details</h2>
          <dl className="detail-grid">
            {fields.map(([label, value]) => (
              <div key={label}>
                <dt>{label}</dt>
                <dd>{value ?? '—'}</dd>
              </div>
            ))}
          </dl>
          <hr className="profile-divider" />
          <InsurancePanel patientId={patient.id} editable={billing && patient.active} />
          <RecallPanel patientId={patient.id} />
          <FeeScheduleField patient={patient} editable={billing && patient.active} />
          {patient.active &&
            (confirming ? (
              <div className="sub-form">
                <p>Deactivate this patient? Their record will remain available in the directory.</p>
                <div className="inline-actions">
                  <button
                    className="danger-button"
                    disabled={deactivate.isPending}
                    onClick={() => deactivate.mutate()}
                  >
                    Confirm deactivation
                  </button>
                  <button className="secondary-button" onClick={() => setConfirming(false)}>
                    Cancel
                  </button>
                </div>
              </div>
            ) : (
              <button className="text-button danger-text" onClick={() => setConfirming(true)}>
                Deactivate patient
              </button>
            ))}
          {deactivate.isError && (
            <p className="error" role="alert">
              {deactivate.error instanceof ApiError
                ? deactivate.error.message
                : 'Unable to deactivate this patient.'}
            </p>
          )}
        </section>
      )}
    </main>
  );
}
