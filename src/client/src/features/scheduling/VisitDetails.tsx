import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { Link } from 'react-router';
import { ApiError, post } from '../../lib/http';
import { canRecordPayments, loadSession, STAFF_SESSION_KEY } from '../auth/staff-session';
import { ProcedureCompletionPanel } from '../treatments/ProcedureCompletionPanel';
import { invalidateTreatment } from '../treatments/treatment-api';
import {
  changeVisit,
  type Appointment,
  type ScheduleOptions,
  type VisitAction,
} from './schedule-api';
import { displayAppointmentDate, displayTime, statusLabel } from './schedule-time';

export function VisitDetails({
  item,
  options,
  edit,
  close,
}: {
  item: Appointment;
  options: ScheduleOptions;
  edit: () => void;
  close: () => void;
}) {
  const [confirmCancel, setConfirmCancel] = useState(false);
  const queryClient = useQueryClient();
  const session = useQuery({
    queryKey: STAFF_SESSION_KEY,
    queryFn: ({ signal }) => loadSession(signal),
  });
  const mutation = useMutation({
    mutationFn: ({ action, reason }: { action: VisitAction; reason?: string }) =>
      changeVisit(item, action, reason),
    onSuccess: async () => {
      setConfirmCancel(false);
      await invalidateTreatment(queryClient, item.patientId);
    },
  });
  const assigned = options.clinicalProviderId === item.providerId;
  const treatmentNames = [
    ...new Set(
      item.treatments
        .filter(
          (treatment) =>
            treatment.active || item.status === 'Cancelled' || item.status === 'NoShow',
        )
        .map((treatment) => `${treatment.procedureName}${treatment.active ? '' : ' (released)'}`),
    ),
  ];
  const available: [VisitAction, string][] = [];
  if (item.status === 'Scheduled')
    available.push(['check-in', 'Check in'], ['no-show', 'Mark no show']);
  if (item.status === 'CheckedIn' && assigned) available.push(['start', 'Start visit']);
  if (item.status === 'InTreatment' && assigned) available.push(['complete', 'Complete visit']);
  if (item.status === 'Completed') available.push(['check-out', 'Check out']);
  const times = [
    ['Arrived', item.actualArrival],
    ['Started', item.actualStart],
    ['Ended', item.actualEnd],
    ['Checked out', item.actualCheckout],
    [
      `Confirmed${item.confirmedVia ? ` (${item.confirmedVia.toLowerCase()})` : ''}`,
      item.confirmedAt,
    ],
  ];

  function cancel(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const reason = new FormData(event.currentTarget).get('reason');
    mutation.mutate({ action: 'cancel', reason: typeof reason === 'string' ? reason : undefined });
  }

  return (
    <section
      className="surface form-surface scheduling-editor visit-details"
      aria-label="Selected appointment"
    >
      <div className="section-heading">
        <h2>{item.patientName}</h2>
        <button className="secondary-button" onClick={close}>
          Close visit
        </button>
      </div>
      <div className="visit-facts">
        <p>
          <strong>{statusLabel[item.status]}</strong> · {item.appointmentTypeName}
        </p>
        {treatmentNames.length > 0 && <p>Linked treatment: {treatmentNames.join(', ')}</p>}
        <p className="visit-time">
          {displayAppointmentDate(item.scheduledStart, options.timezone)}
          {' – '}
          {displayTime(item.scheduledEnd, options.timezone)}
        </p>
        <p className="muted">
          {item.providerName} · {item.operatoryName}
        </p>
        {item.exam && (
          <p className="muted">
            Exam: {item.exam.providerName} at {displayTime(item.exam.start, options.timezone)}–
            {displayTime(item.exam.end, options.timezone)}
          </p>
        )}
      </div>
      <div className="visit-links">
        <Link className="text-button" to={`/patients/${item.patientId}`}>
          Open patient profile
        </Link>
        {['Scheduled', 'CheckedIn'].includes(item.status) && (
          <VisitLinkButton appointmentId={item.id} />
        )}
      </div>
      {['InTreatment', 'Completed', 'CheckedOut'].includes(item.status) && (
        <p>
          <Link className="primary-button" to={`/appointments/${item.id}/checkout`}>
            {item.status === 'CheckedOut' ? 'Visit summary' : 'Checkout'}
          </Link>
        </p>
      )}
      {!!options.clinicalProviderId &&
        ['InTreatment', 'Completed', 'CheckedOut'].includes(item.status) && (
          <p>
            <Link
              className="text-button"
              to={`/patients/${item.patientId}?tab=notes&visit=${item.id}`}
            >
              Open visit note
            </Link>
          </p>
        )}
      {canRecordPayments(session.data) &&
        (item.status === 'Completed' || item.status === 'CheckedOut') && (
          <p>
            <Link className="text-button" to={`/patients/${item.patientId}?tab=billing`}>
              Open patient ledger
            </Link>
          </p>
        )}
      {times.some(([, value]) => value) && (
        <dl className="detail-grid">
          {times.map(
            ([label, value]) =>
              value && (
                <div key={label}>
                  <dt>{label}</dt>
                  <dd>{displayAppointmentDate(value, options.timezone)}</dd>
                </div>
              ),
          )}
        </dl>
      )}
      {item.cancellationReason && (
        <p className="record-text">Cancellation reason: {item.cancellationReason}</p>
      )}
      {(item.status === 'CheckedIn' || item.status === 'InTreatment') && !assigned && (
        <p className="muted">The assigned provider manages treatment for this visit.</p>
      )}
      {mutation.isError && (
        <p className="error" role="alert">
          {mutation.error instanceof ApiError
            ? mutation.error.message
            : 'Unable to update the visit.'}
        </p>
      )}
      <div className="inline-actions visit-actions">
        {available.map(([action, label]) => (
          <button
            className="secondary-button"
            key={action}
            disabled={mutation.isPending}
            onClick={() => mutation.mutate({ action })}
          >
            {label}
          </button>
        ))}
        {item.status === 'Scheduled' && (
          <button className="secondary-button" onClick={edit}>
            Reschedule
          </button>
        )}
        {(item.status === 'Scheduled' || item.status === 'CheckedIn') && !confirmCancel && (
          <button className="text-button danger-text" onClick={() => setConfirmCancel(true)}>
            Cancel appointment
          </button>
        )}
      </div>
      {confirmCancel && (
        <form className="sub-form" onSubmit={cancel}>
          <div className="field">
            <label htmlFor="cancel-reason">Reason (optional)</label>
            <input id="cancel-reason" name="reason" maxLength={200} />
          </div>
          <div className="inline-actions">
            <button className="danger-button" disabled={mutation.isPending}>
              Confirm cancellation
            </button>
            <button
              className="secondary-button"
              type="button"
              onClick={() => setConfirmCancel(false)}
            >
              Keep appointment
            </button>
          </div>
        </form>
      )}
      {assigned && ['InTreatment', 'Completed', 'CheckedOut'].includes(item.status) && (
        <ProcedureCompletionPanel visit={item} />
      )}
    </section>
  );
}

/** Makes the patient's phone page for this visit and texts it to them, within their consent. */
function VisitLinkButton({ appointmentId }: { appointmentId: string }) {
  const [result, setResult] = useState<{ url: string; text: string | null } | null>(null);
  const create = useMutation({
    mutationFn: async () => {
      const response = await post(`/appointments/${appointmentId}/visit-link?text=true`, {});
      if (!response.ok) throw new Error('Unable to make the link.');
      const body = (await response.json()) as { path: string; text: string | null };
      return { url: `${window.location.origin}${body.path}`, text: body.text };
    },
    onSuccess: setResult,
  });
  return (
    <div className="visit-link">
      <button
        className="secondary-button"
        disabled={create.isPending}
        onClick={() => create.mutate()}
      >
        Text the visit page
      </button>
      {result && (
        <p className="muted">
          {result.text === 'Sent' ? 'Texted to the patient. ' : `Not texted: ${result.text} `}
          <a href={result.url} target="_blank" rel="noreferrer">
            Open the patient's page
          </a>
        </p>
      )}
      {create.isError && (
        <p className="error" role="alert">
          {create.error.message}
        </p>
      )}
    </div>
  );
}
