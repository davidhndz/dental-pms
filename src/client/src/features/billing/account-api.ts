import { z } from 'zod';
import { getJson, post, writeJson } from '../../lib/http';
import { account } from './ledger-api';

const installment = z.object({
  number: z.number(),
  due: z.iso.date(),
  amount: z.string(),
  paid: z.string(),
  status: z.string(),
});
const paymentPlan = z.object({
  id: z.uuid(),
  patientId: z.uuid(),
  patientName: z.string(),
  description: z.string(),
  total: z.string(),
  paid: z.string(),
  months: z.number(),
  firstDue: z.iso.date(),
  cancelled: z.boolean(),
  installments: z.array(installment),
});
const member = z.object({
  id: z.uuid(),
  name: z.string(),
  birthDate: z.iso.date(),
  guarantor: z.boolean(),
  active: z.boolean(),
  account,
});
const family = z.object({
  guarantorId: z.uuid(),
  guarantorName: z.string(),
  members: z.array(member),
  account,
  plans: z.array(paymentPlan),
});
const statement = z.object({
  practiceName: z.string(),
  practicePhone: z.string().nullable(),
  practiceEmail: z.string().nullable(),
  statementDate: z.iso.date(),
  guarantorName: z.string(),
  guarantorPhone: z.string().nullable(),
  members: z.array(member),
  activity: z.array(
    z.object({ at: z.string(), patient: z.string(), description: z.string(), amount: z.string() }),
  ),
  account,
  amountDue: z.string(),
  upcomingInstallments: z.array(installment),
});
const aging = z.object({
  totals: account,
  accounts: z.array(
    z.object({ guarantorId: z.uuid(), guarantorName: z.string(), members: z.number(), account }),
  ),
});

export type PaymentPlan = z.infer<typeof paymentPlan>;
export type Family = z.infer<typeof family>;
export type Statement = z.infer<typeof statement>;
export type PracticeAging = z.infer<typeof aging>;

export const accountKeys = {
  family: (patientId: string) => ['family', patientId],
  statement: (patientId: string) => ['statement', patientId],
  aging: ['billing-aging'],
};

export const loadFamily = (patientId: string, signal: AbortSignal) =>
  getJson(`/patients/${patientId}/family`, family, signal);
export const loadStatement = (patientId: string, signal: AbortSignal) =>
  getJson(`/patients/${patientId}/statement`, statement, signal);
export const loadAging = (signal: AbortSignal) => getJson('/billing/aging', aging, signal);

export const setGuarantor = (patientId: string, guarantorId: string | null) =>
  writeJson(`/patients/${patientId}/guarantor`, 'PUT', { guarantorId }, family);

export const createPaymentPlan = (
  patientId: string,
  values: { amount: string; months: number; firstDue: string | null; description: string },
) => writeJson(`/patients/${patientId}/payment-plans`, 'POST', values, paymentPlan);

export const cancelPaymentPlan = (id: string) => post(`/payment-plans/${id}/cancel`, {});
