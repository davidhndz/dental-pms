import { z } from 'zod';
import { getJson, post, writeJson } from '../../lib/http';

export const coverageRank = z.enum(['Primary', 'Secondary']);
export const relationship = z.enum(['Self', 'Spouse', 'Child', 'Other']);
const limit = z.object({
  label: z.string(),
  codes: z.string(),
  count: z.number(),
  months: z.number(),
});
const carrier = z.object({
  id: z.uuid(),
  name: z.string(),
  payerId: z.string().nullable(),
  phone: z.string().nullable(),
  active: z.boolean(),
  version: z.uuid(),
});
const plan = z.object({
  id: z.uuid(),
  carrierId: z.uuid(),
  carrierName: z.string(),
  name: z.string(),
  groupNumber: z.string().nullable(),
  annualMaximum: z.number(),
  deductible: z.number(),
  preventivePercent: z.number(),
  basicPercent: z.number(),
  majorPercent: z.number(),
  feeScheduleId: z.uuid().nullable(),
  limits: z.array(limit),
  active: z.boolean(),
  version: z.uuid(),
});
const coverage = z.object({
  id: z.uuid(),
  rank: coverageRank,
  plan,
  relationship,
  subscriberName: z.string(),
  subscriberBirthDate: z.iso.date().nullable(),
  memberId: z.string(),
  effectiveFrom: z.iso.date().nullable(),
  usedThisYear: z.number(),
  maximumLeft: z.number(),
  deductibleMet: z.number(),
  deductibleLeft: z.number(),
  version: z.uuid(),
});
const line = z.object({ label: z.string(), amount: z.number() });
const estimates = z.object({
  hasCoverage: z.boolean(),
  planLabel: z.string().nullable(),
  items: z.array(
    z.object({
      treatmentItemId: z.uuid(),
      code: z.string(),
      fee: z.string(),
      category: z.string(),
      insurancePays: z.string(),
      secondaryPays: z.string(),
      patientPays: z.string(),
      lines: z.array(line),
    }),
  ),
  totalFee: z.string(),
  totalInsurance: z.string(),
  totalPatient: z.string(),
});

export type Carrier = z.infer<typeof carrier>;
export type InsurancePlan = z.infer<typeof plan>;
export type Coverage = z.infer<typeof coverage>;
export type CoverageRank = z.infer<typeof coverageRank>;
export type Relationship = z.infer<typeof relationship>;
export type FrequencyLimit = z.infer<typeof limit>;
export type TreatmentEstimates = z.infer<typeof estimates>;

export const insuranceKeys = {
  carriers: ['insurance-carriers'],
  plans: ['insurance-plans'],
  coverage: (patientId: string) => ['coverage', patientId],
  estimates: (patientId: string) => ['treatment-estimates', patientId],
};

export const loadCarriers = (signal: AbortSignal) =>
  getJson('/insurance/carriers', z.array(carrier), signal);
export const loadPlans = (signal: AbortSignal) =>
  getJson('/insurance/plans', z.array(plan), signal);
export const loadCoverage = (patientId: string, signal: AbortSignal) =>
  getJson(`/patients/${patientId}/coverage`, z.array(coverage), signal);
export const loadEstimates = (patientId: string, signal: AbortSignal) =>
  getJson(`/patients/${patientId}/treatment-estimates`, estimates, signal);

export function saveCarrier(
  values: { name: string; payerId: string | null; phone: string | null; active: boolean },
  existing?: Carrier,
) {
  return writeJson(
    existing ? `/insurance/carriers/${existing.id}` : '/insurance/carriers',
    existing ? 'PUT' : 'POST',
    { ...values, expectedVersion: existing?.version },
    carrier,
  );
}

export type PlanValues = Omit<InsurancePlan, 'id' | 'carrierName' | 'version'>;

export function savePlan(values: PlanValues, existing?: InsurancePlan) {
  return writeJson(
    existing ? `/insurance/plans/${existing.id}` : '/insurance/plans',
    existing ? 'PUT' : 'POST',
    { ...values, expectedVersion: existing?.version },
    plan,
  );
}

export type CoverageValues = {
  planId: string;
  rank: CoverageRank;
  relationship: Relationship;
  subscriberName: string | null;
  subscriberBirthDate: string | null;
  memberId: string;
  effectiveFrom: string | null;
  usedThisYear: number;
  deductibleMet: number;
};

export function addCoverage(patientId: string, values: CoverageValues) {
  return writeJson(`/patients/${patientId}/coverage`, 'POST', values, coverage);
}

export function updateCoverage(existing: Coverage, values: CoverageValues) {
  return writeJson(
    `/coverage/${existing.id}`,
    'PUT',
    { ...values, expectedVersion: existing.version },
    coverage,
  );
}

export function endCoverage(id: string) {
  return post(`/coverage/${id}/end`, {});
}
