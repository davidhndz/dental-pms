import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { useParams } from 'react-router';
import { z } from 'zod';
import { CardForm, payWithCard } from '../payments/CardForm';
import { ApiError, getJson, post } from '../../lib/http';

const page = z.object({
  practice: z.string(),
  practicePhone: z.string().nullable(),
  firstName: z.string(),
  start: z.string(),
  type: z.string(),
  provider: z.string(),
  confirmed: z.boolean(),
  canConfirm: z.boolean(),
  intakeSent: z.boolean(),
  patientOwes: z.string(),
  treatment: z.array(
    z.object({
      procedure: z.string(),
      tooth: z.string().nullable(),
      fee: z.string(),
      status: z.string(),
    }),
  ),
});

const money = (value: string) =>
  Number(value).toLocaleString(undefined, { style: 'currency', currency: 'USD' });
const lines = (value: string) =>
  value
    .split(/[\n,]/)
    .map((item) => item.trim())
    .filter(Boolean);

async function send(path: string, body: object) {
  const response = await post(path, body);
  if (!response.ok) {
    const problem = (await response.json().catch(() => ({}))) as { title?: string; code?: string };
    throw new ApiError(response.status, problem.code, problem.title ?? 'Something went wrong.');
  }
}

/** The patient's page for one visit, opened from a text. No account: the link is the key. */
export function VisitPage() {
  const { token = '' } = useParams();
  const queryClient = useQueryClient();
  // One ID per page load, so a double tap on Pay is recognised as the same payment.
  const [payRequest] = useState(() => crypto.randomUUID());
  const visit = useQuery({
    queryKey: ['visit-page', token],
    queryFn: ({ signal }) => getJson(`/visit/${token}`, page, signal),
    retry: false,
  });
  const confirm = useMutation({
    mutationFn: () => send(`/visit/${token}/confirm`, {}),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['visit-page', token] }),
  });

  if (visit.isPending)
    return (
      <main className="visit-page" role="status">
        Loading your visit…
      </main>
    );
  if (visit.isError)
    return (
      <main className="visit-page">
        <h1>Link expired</h1>
        <p>
          {visit.error instanceof ApiError
            ? visit.error.message
            : 'Unable to open this page. Please try again.'}
        </p>
      </main>
    );
  const data = visit.data;
  const when = new Date(data.start);
  return (
    <main className="visit-page">
      <p className="visit-practice">{data.practice}</p>
      <h1>Hi {data.firstName}</h1>
      <section className="visit-card">
        <h2>Your visit</h2>
        <p className="visit-when">
          {when.toLocaleDateString(undefined, { weekday: 'long', month: 'long', day: 'numeric' })}
          <br />
          {when.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' })}
        </p>
        <p>
          {data.type} with {data.provider}
        </p>
        {data.confirmed ? (
          <p className="visit-done">✓ You're confirmed</p>
        ) : data.canConfirm ? (
          <button
            className="primary-button visit-button"
            disabled={confirm.isPending}
            onClick={() => confirm.mutate()}
          >
            Confirm my visit
          </button>
        ) : null}
        {data.practicePhone && (
          <p className="muted">
            Need to change it? Call <a href={`tel:${data.practicePhone}`}>{data.practicePhone}</a>.
          </p>
        )}
      </section>
      <IntakeCard token={token} sent={data.intakeSent} />
      {data.treatment.length > 0 && (
        <section className="visit-card">
          <h2>Your treatment plan</h2>
          <ul className="visit-treatment">
            {data.treatment.map((item, index) => (
              <li key={index}>
                <span>
                  {item.procedure}
                  {item.tooth && `, tooth ${item.tooth}`}
                  <small>{item.status}</small>
                </span>
                <strong>{money(item.fee)}</strong>
              </li>
            ))}
          </ul>
          <p className="muted">Fees before insurance. We'll go over your estimate at the visit.</p>
        </section>
      )}
      {Number(data.patientOwes) > 0 && (
        <section className="visit-card">
          <h2>Balance</h2>
          <p className="visit-when">{money(data.patientOwes)}</p>
          <p className="muted">You can pay now, or at your visit.</p>
          <CardForm
            submitLabel={`Pay ${money(data.patientOwes)}`}
            onPay={(card) => payWithCard(`/visit/${token}/pay`, { requestId: payRequest, card })}
            onPaid={() => void queryClient.invalidateQueries({ queryKey: ['visit-page', token] })}
          />
        </section>
      )}
    </main>
  );
}

function IntakeCard({ token, sent }: { token: string; sent: boolean }) {
  const queryClient = useQueryClient();
  const [open, setOpen] = useState(!sent);
  const [values, setValues] = useState({
    phone: '',
    email: '',
    allergies: '',
    medications: '',
    conditions: '',
    notes: '',
    texts: true,
    signature: '',
  });
  const submit = useMutation({
    mutationFn: () =>
      send(`/visit/${token}/intake`, {
        phone: values.phone || null,
        email: values.email || null,
        allergies: lines(values.allergies),
        medications: lines(values.medications),
        conditions: lines(values.conditions),
        notes: values.notes || null,
        textConsent: values.texts,
        signatureName: values.signature,
      }),
    onSuccess: async () => {
      setOpen(false);
      await queryClient.invalidateQueries({ queryKey: ['visit-page', token] });
    },
  });
  const field = (name: keyof typeof values) => (event: { target: { value: string } }) =>
    setValues((current) => ({ ...current, [name]: event.target.value }));

  function onSubmit(event: FormEvent) {
    event.preventDefault();
    submit.mutate();
  }

  if (!open)
    return (
      <section className="visit-card">
        <h2>Health history</h2>
        <p className="visit-done">✓ Thanks, we have your form.</p>
        <button className="text-button" onClick={() => setOpen(true)}>
          Change my answers
        </button>
      </section>
    );
  return (
    <section className="visit-card">
      <h2>Before your visit</h2>
      <p className="muted">
        Check your details and tell us about your health. Your dentist reviews this before it goes
        on your record.
      </p>
      <form className="visit-form" onSubmit={onSubmit}>
        <label>
          Mobile number (if it changed)
          <input type="tel" autoComplete="tel" value={values.phone} onChange={field('phone')} />
        </label>
        <label>
          Email (if it changed)
          <input type="email" autoComplete="email" value={values.email} onChange={field('email')} />
        </label>
        <label>
          Allergies (one per line)
          <textarea rows={2} value={values.allergies} onChange={field('allergies')} />
        </label>
        <label>
          Medicines you take (one per line)
          <textarea rows={2} value={values.medications} onChange={field('medications')} />
        </label>
        <label>
          Health conditions (one per line)
          <textarea rows={2} value={values.conditions} onChange={field('conditions')} />
        </label>
        <label>
          Anything else we should know?
          <textarea rows={2} value={values.notes} onChange={field('notes')} />
        </label>
        <label className="visit-check">
          <input
            type="checkbox"
            checked={values.texts}
            onChange={(event) =>
              setValues((current) => ({ ...current, texts: event.target.checked }))
            }
          />
          Text me appointment reminders
        </label>
        <label>
          Type your full name to sign
          <input
            required
            autoComplete="name"
            value={values.signature}
            onChange={field('signature')}
          />
        </label>
        {submit.isError && (
          <p className="error" role="alert">
            {submit.error instanceof ApiError ? submit.error.message : 'Unable to send. Try again.'}
          </p>
        )}
        <button className="primary-button visit-button" disabled={submit.isPending}>
          {submit.isPending ? 'Sending…' : 'Send to the office'}
        </button>
      </form>
    </section>
  );
}
