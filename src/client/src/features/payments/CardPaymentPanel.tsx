import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { z } from 'zod';
import { writeJson } from '../../lib/http';
import { CardForm, payWithCard } from './CardForm';

const amountPattern = /^\d+(\.\d{1,2})?$/;

/** Take a card at the desk, or text the patient a link to pay. Both post to the ledger once the card is approved. */
export function CardPaymentPanel({
  patientId,
  onDone,
  onCancel,
}: {
  patientId: string;
  onDone: (message: string) => void;
  onCancel: () => void;
}) {
  const [amount, setAmount] = useState('');
  const [requestId] = useState(() => crypto.randomUUID());
  const valid = amountPattern.test(amount) && Number(amount) > 0;
  const fixed = Number(amount).toFixed(2);
  const link = useMutation({
    mutationFn: () =>
      writeJson(
        `/patients/${patientId}/payment-links`,
        'POST',
        { amount: fixed, text: true },
        z.object({ path: z.string(), text: z.string().nullable() }),
      ),
    onSuccess: (result) =>
      onDone(
        result.text === 'Sent'
          ? `Payment link for $${fixed} texted to the patient.`
          : `Link made but not texted (${result.text ?? 'texting is off'}): ${window.location.origin}${result.path}`,
      ),
  });
  return (
    <div className="card-payment-panel">
      <label>
        Amount
        <input
          inputMode="decimal"
          value={amount}
          onChange={(event) => setAmount(event.target.value.trim())}
          aria-invalid={amount !== '' && !valid}
        />
      </label>
      {valid && (
        <CardForm
          submitLabel={`Charge $${fixed}`}
          onPay={(card) =>
            payWithCard(`/patients/${patientId}/card-payments`, { requestId, amount: fixed, card })
          }
          onPaid={(result) =>
            onDone(`Card payment of $${result.amount} recorded (${result.card}).`)
          }
        />
      )}
      <div className="inline-actions">
        <button
          className="secondary-button"
          type="button"
          disabled={!valid || link.isPending}
          onClick={() => link.mutate()}
        >
          Text a pay link instead
        </button>
        <button className="text-button" type="button" onClick={onCancel}>
          Cancel
        </button>
      </div>
      {link.isError && (
        <p className="error" role="alert">
          {link.error.message}
        </p>
      )}
    </div>
  );
}
