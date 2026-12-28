import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';

const estimate = z.object({
  fee: z.number(),
  category: z.string(),
  coveragePercent: z.number(),
  deductibleApplied: z.number(),
  insurancePays: z.number(),
  patientPays: z.number(),
  cappedByMaximum: z.boolean(),
  hasPlan: z.boolean(),
  planLabel: z.string(),
  lines: z.array(z.object({ label: z.string(), amount: z.number() })),
  secondaryPays: z.number().optional(),
  secondaryLabel: z.string().nullable().optional(),
});
const payment = z.object({
  months: z.number(),
  monthly: z.number(),
  last: z.number(),
  total: z.number(),
  label: z.string(),
});
export const optionKind = z.enum(['SameDay', 'Lab', 'InOffice', 'Defer']);
const proposedTime = z.object({
  start: z.string(),
  end: z.string(),
  providerName: z.string(),
  text: z.string(),
});
const option = z.object({
  kind: optionKind,
  title: z.string(),
  description: z.string(),
  available: z.boolean(),
  readyAt: z.string().nullable(),
  readyText: z.string().nullable(),
  fittingStart: z.string().nullable(),
  fittingText: z.string().nullable(),
  estimate: estimate.nullable(),
  payments: z.array(payment),
  note: z.string().nullable(),
  // Soonest open times for a visit booked later. Presentations saved before this existed have none.
  times: z
    .array(proposedTime)
    .nullish()
    .transform((value) => value ?? []),
});
const item = z.object({
  treatmentItemId: z.uuid(),
  key: z.string(),
  findingId: z.uuid().nullable(),
  toothNumber: z.number().nullable(),
  condition: z.string().nullable(),
  surfaces: z.array(z.string()),
  doctorNote: z.string().nullable(),
  procedure: z.string(),
  code: z.string(),
  headline: z.string(),
  explanation: z.string(),
  whyNow: z.string(),
  options: z.array(option),
});
const content = z.object({
  items: z.array(item),
  summary: z.string(),
  caveats: z.array(z.string()),
  writtenBy: z.string(),
  agentRunId: z.uuid().nullable(),
  fallbackReason: z.string().nullable(),
  builtAt: z.string(),
});
const choice = z.object({
  treatmentItemId: z.uuid(),
  kind: optionKind,
  months: z.number(),
  outcome: z.string(),
  readyAt: z.string().nullable(),
  fittingStart: z.string().nullable(),
  jobId: z.uuid().nullable(),
  appointmentId: z.uuid().nullable(),
  paymentLabel: z.string().nullable(),
});
export const presentationStatus = z.enum(['Draft', 'Presented', 'Accepted', 'Declined']);
const presentation = z.object({
  id: z.uuid(),
  patientId: z.uuid(),
  scanId: z.uuid().nullable(),
  status: presentationStatus,
  version: z.uuid(),
  createdAt: z.string(),
  content,
  choices: z.array(choice).nullable(),
  signatureName: z.string().nullable(),
  signed: z.boolean(),
  decidedAt: z.string().nullable(),
  agentRun: z
    .object({
      model: z.string(),
      outcome: z.string(),
      detail: z.string().nullable(),
      durationMs: z.number(),
      inputTokens: z.number(),
      outputTokens: z.number(),
      trace: z.array(z.object({ step: z.string(), detail: z.string() })),
    })
    .nullable(),
});
const summary = z.object({
  id: z.uuid(),
  status: presentationStatus,
  createdAt: z.string(),
  decidedAt: z.string().nullable(),
  treatments: z.array(z.string()),
  writtenBy: z.string(),
});

export type Presentation = z.infer<typeof presentation>;
export type PresentedItem = z.infer<typeof item>;
export type CaseOption = z.infer<typeof option>;
export type OptionKind = z.infer<typeof optionKind>;
export type PresentationSummary = z.infer<typeof summary>;
export type Choice = {
  treatmentItemId: string;
  kind: OptionKind;
  months: number;
  fittingIndex?: number;
};

export const presentationKeys = {
  list: (patientId: string) => ['presentations', patientId],
  one: (id: string) => ['presentation', id],
};

export function listPresentations(patientId: string, signal: AbortSignal) {
  return getJson(`/patients/${patientId}/presentations`, z.array(summary), signal);
}

export function getPresentation(id: string, signal: AbortSignal) {
  return getJson(`/presentations/${id}`, presentation, signal);
}

export function preparePresentation(
  patientId: string,
  scanId: string | null,
  treatmentItemIds: string[],
) {
  return writeJson(
    `/patients/${patientId}/presentations`,
    'POST',
    { scanId, treatmentItemIds },
    presentation,
  );
}

export function editPresentationText(
  current: Presentation,
  items: { treatmentItemId: string; headline: string; explanation: string; whyNow: string }[],
  summaryText: string,
) {
  return writeJson(
    `/presentations/${current.id}/text`,
    'PUT',
    { version: current.version, items, summary: summaryText },
    presentation,
  );
}

export function presentToPatient(current: Presentation) {
  return writeJson(
    `/presentations/${current.id}/present`,
    'POST',
    { version: current.version },
    presentation,
  );
}

export function refreshOptions(current: Presentation) {
  return writeJson(
    `/presentations/${current.id}/refresh`,
    'POST',
    { version: current.version },
    presentation,
  );
}

export function acceptPresentation(
  current: Presentation,
  choices: Choice[],
  signatureName: string,
  signature: string,
) {
  return writeJson(
    `/presentations/${current.id}/accept`,
    'POST',
    { version: current.version, choices, signatureName, signature },
    presentation,
  );
}

export function declinePresentation(current: Presentation) {
  return writeJson(
    `/presentations/${current.id}/decline`,
    'POST',
    { version: current.version },
    presentation,
  );
}

const money = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
export function usd(amount: number) {
  return money.format(amount);
}

/** The option a patient sees first: the earliest one that can actually be done. */
export function defaultKind(options: CaseOption[]): OptionKind {
  const pick =
    options.find((option) => option.available && option.kind !== 'Defer') ??
    options.find((option) => option.available) ??
    options[0];
  return pick.kind;
}
