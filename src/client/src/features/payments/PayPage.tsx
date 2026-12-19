import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useParams } from 'react-router';
import { z } from 'zod';
import { getJson } from '../../lib/http';
import { CardForm, payWithCard, type PaymentResult } from './CardForm';

const payPage = z.object({
  practice: z.string(),
  firstName: z.string(),
  amount: z.string(),
  status: z.string(),
  paid: z.string().nullable(),
  processor: z.string(),
});
const money = (value: string) =>
  Number(value).toLocaleString(undefined, { style: 'currency', currency: 'USD' });

/** The page a text-to-pay link opens on the patient's phone. No sign-in; the link itself is the key. */
export function PayPage() {
  const token = useParams().token ?? '';
  const queryClient = useQueryClient();
  const [receipt, setReceipt] = useState<PaymentResult | null>(null);
  const page = useQuery({
    queryKey: ['pay-page', token],
    queryFn: ({ signal }) => getJson(`/pay/${token}`, payPage, signal),
    retry: false,
  });
  if (page.isPending)
    return (
      <main className="visit-page" role="status">
        Loading…
      </main>
    );
  if (page.isError)
    return (
      <main className="visit-page">
        <p className="error" role="alert">
          {page.error.message}
        </p>
      </main>
    );
  const data = page.data;
  return (
    <main className="visit-page">
      <header className="visit-header">
        <p className="eyebrow">{data.practice}</p>
        <h1>Hi {data.firstName}</h1>
      </header>
      <section className="visit-card">
        <h2>Amount due</h2>
        <p className="visit-when">{money(data.amount)}</p>
        {data.status === 'Paid' || receipt ? (
          <p role="status">
            Paid{receipt?.card ? ` with ${receipt.card}` : ''}. Thank you, a receipt is on your
            account.
          </p>
        ) : (
          <CardForm
            submitLabel={`Pay ${money(data.amount)}`}
            onPay={(card) => payWithCard(`/pay/${token}`, card)}
            onPaid={(result) => {
              setReceipt(result);
              void queryClient.invalidateQueries({ queryKey: ['pay-page', token] });
            }}
          />
        )}
      </section>
    </main>
  );
}
