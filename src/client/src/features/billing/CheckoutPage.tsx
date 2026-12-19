import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { Link, useParams } from 'react-router';
import { z } from 'zod';
import { ApiError, getJson } from '../../lib/http';
import { canRecordPayments, loadSession, STAFF_SESSION_KEY } from '../auth/staff-session';
import { patientRecall } from '../recall/recall-api';
import {
  appointment,
  changeVisit,
  getScheduleOptions,
  saveAppointment,
} from '../scheduling/schedule-api';
import { displayAppointmentDate, displayTime } from '../scheduling/schedule-time';
import { account, paymentMethod, postLedger, usd } from './ledger-api';

const slot = z.object({
  start: z.string(),
  end: z.string(),
  providerId: z.uuid(),
  providerName: z.string(),
  operatoryId: z.uuid(),
  operatoryName: z.string(),
});
const checkout = z.object({
  appointment,
  procedures: z.array(
    z.object({
      id: z.uuid(),
      code: z.string(),
      name: z.string(),
      tooth: z.number().nullable(),
      fee: z.string(),
      insurance: z.string(),
      patient: z.string(),
    }),
  ),
  todayFees: z.string(),
  todayInsurance: z.string(),
  todayPatient: z.string(),
  paymentsToday: z.array(z.object({ at: z.string(), amount: z.string(), method: z.string() })),
  account,
  familyAmountDue: z.string(),
  guarantorId: z.uuid(),
  guarantorName: z.string(),
  recalls: z.array(patientRecall),
  nextVisit: z
    .object({
      recallTypeId: z.uuid(),
      recallName: z.string(),
      dueOn: z.iso.date(),
      appointmentTypeId: z.uuid(),
      appointmentTypeName: z.string(),
      durationMinutes: z.number(),
      slots: z.array(slot),
    })
    .nullable(),
  openTreatment: z.array(
    z.object({
      id: z.uuid(),
      code: z.string(),
      name: z.string(),
      tooth: z.number().nullable(),
      fee: z.string(),
      status: z.string(),
    }),
  ),
});
type Checkout = z.infer<typeof checkout>;

/**
 * One screen to send the patient home: what was done today and what it cost, collect a payment, book the next
 * cleaning from suggested times, print the visit summary, and check out. Every action uses the normal endpoints.
 */
export function CheckoutPage() {
  const { id = '' } = useParams();
  const queryClient = useQueryClient();
  const key = ['checkout', id];
  const data = useQuery({
    queryKey: key,
    queryFn: ({ signal }) => getJson(`/appointments/${id}/checkout`, checkout, signal),
  });
  const options = useQuery({
    queryKey: ['schedule-options'],
    queryFn: ({ signal }) => getScheduleOptions(signal),
  });
  const session = useQuery({
    queryKey: STAFF_SESSION_KEY,
    queryFn: ({ signal }) => loadSession(signal),
  });
  const refresh = () => queryClient.invalidateQueries({ queryKey: key });
  const finish = useMutation({
    mutationFn: () => changeVisit(data.data!.appointment, 'check-out'),
    onSuccess: async () => {
      await Promise.all([refresh(), queryClient.invalidateQueries({ queryKey: ['appointments'] })]);
    },
  });

  if (data.isPending)
    return (
      <main className="workspace-content" role="status">
        Preparing checkout…
      </main>
    );
  if (data.isError)
    return (
      <main className="workspace-content">
        <p className="error" role="alert">
          Unable to load the checkout.
        </p>
      </main>
    );

  const visit = data.data;
  const item = visit.appointment;
  const zone = options.data?.timezone;
  const done = item.status === 'CheckedOut';

  return (
    <main className="workspace-content checkout">
      <div className="statement-actions no-print">
        <Link className="back-link" to={`/schedule?visit=${item.id}`}>
          ← Back to the schedule
        </Link>
        <div className="inline-actions">
          <button className="secondary-button" onClick={() => window.print()}>
            Print visit summary
          </button>
          {item.status === 'Completed' && (
            <button
              className="primary-button"
              disabled={finish.isPending}
              onClick={() => finish.mutate()}
            >
              Finish checkout
            </button>
          )}
        </div>
      </div>
      {finish.isError && (
        <p className="error" role="alert">
          {finish.error instanceof ApiError ? finish.error.message : 'Unable to check out.'}
        </p>
      )}
      {done && (
        <p className="settings-feedback" role="status">
          Checked out
          {item.actualCheckout && zone ? ` at ${displayTime(item.actualCheckout, zone)}` : ''}.
        </p>
      )}
      {item.status === 'InTreatment' && (
        <p className="muted no-print">
          The visit is still in progress. The provider completes it before checkout.
        </p>
      )}

      <header className="checkout-header">
        <div>
          <h1>{item.patientName}</h1>
          <p className="muted">
            {zone ? displayAppointmentDate(item.scheduledStart, zone) : ''} ·{' '}
            {item.appointmentTypeName} · {item.providerName}
          </p>
        </div>
        <Link className="text-button no-print" to={`/patients/${item.patientId}`}>
          Open patient
        </Link>
      </header>

      <div className="checkout-grid">
        <section className="surface form-surface">
          <h2>Today&apos;s visit</h2>
          {visit.procedures.length === 0 ? (
            <p className="muted">No procedures were recorded for this visit.</p>
          ) : (
            <table className="statement-table">
              <thead>
                <tr>
                  <th scope="col">Procedure</th>
                  <th scope="col">Fee</th>
                  <th scope="col">Insurance est.</th>
                  <th scope="col">Patient</th>
                </tr>
              </thead>
              <tbody>
                {visit.procedures.map((line) => (
                  <tr key={line.id}>
                    <td>
                      <span className="procedure-code">{line.code}</span> {line.name}
                      {line.tooth ? ` · tooth ${line.tooth}` : ''}
                    </td>
                    <td className="amount">{usd(line.fee)}</td>
                    <td className="amount">{usd(line.insurance)}</td>
                    <td className="amount">{usd(line.patient)}</td>
                  </tr>
                ))}
                <tr className="total-row">
                  <th scope="row">Total</th>
                  <td className="amount">{usd(visit.todayFees)}</td>
                  <td className="amount">{usd(visit.todayInsurance)}</td>
                  <td className="amount">{usd(visit.todayPatient)}</td>
                </tr>
              </tbody>
            </table>
          )}
          {visit.openTreatment.length > 0 && (
            <>
              <h3>Still to do</h3>
              <ul className="family-list">
                {visit.openTreatment.map((line) => (
                  <li key={line.id}>
                    <span>
                      <span className="procedure-code">{line.code}</span> {line.name}
                      {line.tooth ? ` · tooth ${line.tooth}` : ''}
                    </span>
                    <span className="muted">
                      {line.status} · {usd(line.fee)}
                    </span>
                  </li>
                ))}
              </ul>
            </>
          )}
        </section>

        <PaymentCard visit={visit} canPay={canRecordPayments(session.data)} refresh={refresh} />
        <NextVisitCard visit={visit} zone={zone} refresh={refresh} />
      </div>
    </main>
  );
}

function PaymentCard({
  visit,
  canPay,
  refresh,
}: {
  visit: Checkout;
  canPay: boolean;
  refresh: () => Promise<void>;
}) {
  // One request id per payment attempt, so a retried submit is never recorded twice.
  const [requestId, setRequestId] = useState(() => crypto.randomUUID());
  const suggested = Number(visit.familyAmountDue) > 0 ? visit.familyAmountDue : '';
  const [amount, setAmount] = useState(suggested);
  const [method, setMethod] = useState<z.infer<typeof paymentMethod>>('Card');
  const [message, setMessage] = useState('');
  const pay = useMutation({
    mutationFn: () =>
      postLedger(
        visit.appointment.patientId,
        { action: 'payment', amount: Number(amount).toFixed(2), method, date: null },
        requestId,
      ),
    onSuccess: async () => {
      setRequestId(crypto.randomUUID());
      setMessage(`Recorded ${usd(Number(amount).toFixed(2))} by ${method.toLowerCase()}.`);
      setAmount('');
      await refresh();
    },
  });

  function submit(event: FormEvent) {
    event.preventDefault();
    setMessage('');
    pay.mutate();
  }

  return (
    <section className="surface form-surface">
      <h2>Payment</h2>
      <div className="estimate-summary">
        <div>
          <span className="muted">Today, patient share</span>
          <strong>{usd(visit.todayPatient)}</strong>
        </div>
        <div>
          <span className="muted">
            {visit.guarantorId === visit.appointment.patientId
              ? 'Amount due'
              : `Due on ${visit.guarantorName}'s account`}
          </span>
          <strong>{usd(visit.familyAmountDue)}</strong>
        </div>
        <div>
          <span className="muted">Insurance expected</span>
          <strong>{usd(visit.account.insurancePending)}</strong>
        </div>
      </div>
      {visit.paymentsToday.map((payment, index) => (
        <p key={index} className="muted">
          Paid today: {usd(payment.amount)} · {payment.method}
        </p>
      ))}
      {message && (
        <p className="settings-feedback" role="status">
          {message}
        </p>
      )}
      {canPay ? (
        <form className="sub-form no-print" onSubmit={submit} aria-label="Collect payment">
          <div className="form-grid">
            <div className="field">
              <label htmlFor="checkout-amount">Amount (USD)</label>
              <input
                id="checkout-amount"
                inputMode="decimal"
                required
                value={amount}
                onChange={(event) => setAmount(event.target.value)}
              />
            </div>
            <div className="field">
              <label htmlFor="checkout-method">Method</label>
              <select
                id="checkout-method"
                value={method}
                onChange={(event) => setMethod(paymentMethod.parse(event.target.value))}
              >
                {paymentMethod.options
                  .filter((option) => option !== 'Insurance')
                  .map((option) => (
                    <option key={option}>{option}</option>
                  ))}
              </select>
            </div>
          </div>
          {pay.isError && (
            <p className="error" role="alert">
              {pay.error instanceof ApiError ? pay.error.message : 'Unable to record the payment.'}
            </p>
          )}
          <button className="primary-button" disabled={pay.isPending || !(Number(amount) > 0)}>
            Collect payment
          </button>
        </form>
      ) : (
        <p className="muted">The front desk collects payment.</p>
      )}
    </section>
  );
}

function NextVisitCard({
  visit,
  zone,
  refresh,
}: {
  visit: Checkout;
  zone?: string;
  refresh: () => Promise<void>;
}) {
  const queryClient = useQueryClient();
  const [booked, setBooked] = useState('');
  const next = visit.nextVisit;
  const book = useMutation({
    mutationFn: (choice: z.infer<typeof slot>) =>
      saveAppointment({
        patientId: visit.appointment.patientId,
        providerId: choice.providerId,
        operatoryId: choice.operatoryId,
        appointmentTypeId: next!.appointmentTypeId,
        scheduledStart: choice.start,
        durationMinutes: next!.durationMinutes,
      }),
    onSuccess: async (result) => {
      setBooked(
        `Booked ${zone ? displayAppointmentDate(result.scheduledStart, zone) : result.scheduledStart} with ${result.providerName}.`,
      );
      await Promise.all([refresh(), queryClient.invalidateQueries({ queryKey: ['recalls'] })]);
    },
  });
  const upcoming = visit.recalls.find((recall) => recall.nextVisit)?.nextVisit;

  return (
    <section className="surface form-surface">
      <h2>Next visit</h2>
      {visit.recalls.map((recall) => (
        <p key={recall.id}>
          <strong>{recall.name}</strong> <span className="muted">due {recall.dueOn}</span>{' '}
          <span className={`recall-status ${recall.status.toLowerCase().replace(' ', '-')}`}>
            {recall.status}
          </span>
        </p>
      ))}
      {booked && (
        <p className="settings-feedback" role="status">
          {booked}
        </p>
      )}
      {upcoming && !booked && zone && (
        <p className="muted">
          Next booked: {displayAppointmentDate(upcoming.start, zone)} · {upcoming.type}
        </p>
      )}
      {next && !booked && (
        <div className="no-print">
          <p className="muted">
            {next.recallName} is due {next.dueOn}. Open {next.appointmentTypeName.toLowerCase()}{' '}
            times:
          </p>
          {next.slots.length === 0 && <p className="muted">No openings found near the due date.</p>}
          <ul className="slot-list">
            {next.slots.map((choice) => (
              <li key={`${choice.start}-${choice.providerId}`}>
                <button
                  className="secondary-button"
                  disabled={book.isPending}
                  onClick={() => book.mutate(choice)}
                >
                  {zone ? displayAppointmentDate(choice.start, zone) : choice.start}
                </button>
                <span className="muted">
                  {' '}
                  {choice.providerName} · {choice.operatoryName}
                </span>
              </li>
            ))}
          </ul>
          {book.isError && (
            <p className="error" role="alert">
              {book.error instanceof ApiError
                ? book.error.message
                : 'That time was just taken. Choose another.'}
            </p>
          )}
        </div>
      )}
      {!next && !upcoming && visit.recalls.length === 0 && (
        <p className="muted">No recall is set for this patient.</p>
      )}
    </section>
  );
}
