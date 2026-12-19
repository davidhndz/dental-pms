import { type FormEvent, useState } from 'react';
import { z } from 'zod';
import { writeJson } from '../../lib/http';

export const paymentResult = z.object({
  id: z.uuid(),
  status: z.string(),
  amount: z.string(),
  card: z.string().nullable(),
  reason: z.string().nullable(),
});
export type PaymentResult = z.infer<typeof paymentResult>;

export type Card = { number: string; expiry: string; cvc: string };

/**
 * Card number, expiry and security code. The number goes straight to the payment request and is never stored by the
 * page; only the brand and last four come back.
 */
export function CardForm({
  submitLabel,
  onPay,
  onPaid,
}: {
  submitLabel: string;
  onPay: (card: Card) => Promise<PaymentResult>;
  onPaid: (result: PaymentResult) => void;
}) {
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const data = new FormData(form);
    setBusy(true);
    setError(null);
    try {
      const result = await onPay({
        number: String(data.get('number') ?? ''),
        expiry: String(data.get('expiry') ?? ''),
        cvc: String(data.get('cvc') ?? ''),
      });
      if (result.status === 'Paid') {
        form.reset();
        onPaid(result);
      } else setError(result.reason ?? 'The card was not accepted.');
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'The payment did not go through.');
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="card-form" onSubmit={submit}>
      <label>
        Card number
        <input name="number" inputMode="numeric" autoComplete="cc-number" required maxLength={23} />
      </label>
      <div className="card-form-row">
        <label>
          Expiry
          <input name="expiry" placeholder="MM/YY" autoComplete="cc-exp" required maxLength={7} />
        </label>
        <label>
          Security code
          <input name="cvc" inputMode="numeric" autoComplete="cc-csc" required maxLength={4} />
        </label>
      </div>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <button className="primary-button" disabled={busy}>
        {busy ? 'Processing…' : submitLabel}
      </button>
      <p className="muted card-form-note">Simulated card processor: no card is charged.</p>
    </form>
  );
}

export const payWithCard = (path: string, body: object) =>
  writeJson(path, 'POST', body, paymentResult);
