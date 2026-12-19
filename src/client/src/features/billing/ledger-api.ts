import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';

export const paymentMethod = z.enum(['Cash', 'Card', 'Check', 'Insurance', 'Other']);
export const ledgerType = z.enum([
  'ProcedureCharge',
  'Payment',
  'DebitAdjustment',
  'CreditAdjustment',
  'PaymentReversal',
]);
const entry = z.object({
  id: z.uuid(),
  type: ledgerType,
  amount: z.string(),
  impact: z.string(),
  description: z.string(),
  transactionAt: z.string(),
  recordedAt: z.string(),
  recordedBy: z.string(),
  paymentMethod: paymentMethod.nullable(),
  referenceTransactionId: z.uuid().nullable(),
  canReverse: z.boolean(),
});
export const account = z.object({
  balance: z.string(),
  insurancePending: z.string(),
  patientPortion: z.string(),
  current: z.string(),
  days31To60: z.string(),
  days61To90: z.string(),
  over90: z.string(),
});
export type Account = z.infer<typeof account>;
const ledger = z.object({
  balance: z.string(),
  account,
  entries: z.array(entry),
  hasMore: z.boolean(),
});

export type LedgerEntry = z.infer<typeof entry>;
export type PaymentMethod = z.infer<typeof paymentMethod>;
export type LedgerForm =
  | { action: 'payment'; amount: string; method: PaymentMethod; date: string | null }
  | {
      action: 'adjustment';
      amount: string;
      type: 'DebitAdjustment' | 'CreditAdjustment';
      reason: string;
    }
  | { action: 'reverse'; id: string; reason: string };

export function getLedger(patientId: string, page: number, signal: AbortSignal) {
  return getJson(`/patients/${patientId}/ledger?page=${page}`, ledger, signal);
}

export function postLedger(patientId: string, values: LedgerForm, requestId: string) {
  switch (values.action) {
    case 'payment':
      return writeJson(
        `/patients/${patientId}/payments`,
        'POST',
        { requestId, amount: values.amount, method: values.method, date: values.date },
        entry,
      );
    case 'adjustment':
      return writeJson(
        `/patients/${patientId}/adjustments`,
        'POST',
        { requestId, amount: values.amount, type: values.type, reason: values.reason },
        entry,
      );
    case 'reverse':
      return writeJson(
        `/ledger/${values.id}/reverse`,
        'POST',
        { requestId, reason: values.reason },
        entry,
      );
  }
}

export function usd(value: string) {
  const negative = value.startsWith('-');
  return `${negative ? '−' : ''}$${(negative ? value.slice(1) : value).replace(/\B(?=(\d{3})+\.)/g, ',')}`;
}
