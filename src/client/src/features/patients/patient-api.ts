import { z } from 'zod';
import { getJson, post, writeJson } from '../../lib/http';

const summary = z.object({
  id: z.uuid(),
  patientNumber: z.string(),
  firstName: z.string(),
  lastName: z.string(),
  birthDate: z.iso.date(),
  phone: z.string().nullable(),
  primaryProviderName: z.string().nullable(),
  active: z.boolean(),
});

const patientSchema = summary.extend({
  email: z.string().nullable(),
  responsibleParty: z.string().nullable(),
  primaryProviderId: z.uuid().nullable(),
  insuranceCarrier: z.string().nullable(),
  insuranceMemberReference: z.string().nullable(),
  feeScheduleId: z.uuid().nullable().optional(),
  version: z.uuid(),
});

const searchSchema = z.object({
  items: z.array(summary),
  page: z.number(),
  pageSize: z.number(),
  total: z.number(),
});

export const providerSchema = z.object({
  id: z.uuid(),
  staffId: z.uuid(),
  resourceId: z.uuid(),
  displayName: z.string(),
  active: z.boolean(),
  version: z.uuid(),
});

export const medicalCategory = z.enum(['Condition', 'Allergy', 'Medication', 'Alert']);
const historyItem = z.object({
  id: z.uuid(),
  type: medicalCategory,
  text: z.string(),
  active: z.boolean(),
  authorName: z.string(),
  recordedAt: z.string(),
  supersedesId: z.uuid().nullable(),
  reviewed: z.boolean(),
  canEdit: z.boolean(),
});

const medicalHistory = z.object({
  entries: z.array(historyItem),
  activeAlerts: z.array(z.object({ id: z.uuid(), text: z.string() })),
  activeAlertCount: z.number(),
  canManageClinicalAlerts: z.boolean(),
  canViewHistory: z.boolean(),
  page: z.number(),
  hasMore: z.boolean(),
});

export type Patient = z.infer<typeof patientSchema>;
export type MedicalHistoryItem = z.infer<typeof historyItem>;
export type MedicalHistory = z.infer<typeof medicalHistory>;
export type Provider = z.infer<typeof providerSchema>;

export const patientFormSchema = z.object({
  firstName: z.string().trim().min(1, 'Enter a first name.').max(100),
  lastName: z.string().trim().min(1, 'Enter a last name.').max(100),
  birthDate: z.iso.date('Enter a valid date of birth.'),
  phone: z.string().trim().max(40),
  email: z.union([z.email('Enter a valid email address.').max(254), z.literal('')]),
  responsibleParty: z.string().trim().max(200),
  primaryProviderId: z.union([z.uuid(), z.literal('')]),
  insuranceCarrier: z.string().trim().max(100),
  insuranceMemberReference: z.string().trim().max(80),
});

export type PatientFormValues = z.infer<typeof patientFormSchema>;

export function searchPatients(
  search: string,
  includeInactive: boolean,
  page: number,
  signal: AbortSignal,
) {
  const parameters = new URLSearchParams({
    search,
    includeInactive: String(includeInactive),
    page: String(page),
  });
  return getJson(`/patients?${parameters}`, searchSchema, signal);
}

export function getPatient(id: string, signal: AbortSignal) {
  return getJson(`/patients/${id}`, patientSchema, signal);
}

export function listProviders(signal: AbortSignal, includeInactive = false) {
  return getJson(
    `/providers?includeInactive=${String(includeInactive)}`,
    z.array(providerSchema),
    signal,
  );
}

export function savePatient(values: PatientFormValues, patient?: Patient) {
  const body = {
    ...values,
    primaryProviderId: values.primaryProviderId || null,
    expectedVersion: patient?.version,
  };
  const path = patient ? `/patients/${patient.id}` : '/patients';
  return writeJson(path, patient ? 'PUT' : 'POST', body, patientSchema);
}

export async function deactivatePatient(patient: Patient) {
  await post(`/patients/${patient.id}/deactivate`, { expectedVersion: patient.version });
}

export function loadMedicalHistory(
  id: string,
  includeHistory: boolean,
  page: number,
  signal: AbortSignal,
) {
  return getJson(
    `/patients/${id}/medical-history?includeHistory=${String(includeHistory)}&page=${page}`,
    medicalHistory,
    signal,
  );
}

type HistoryValues = Pick<MedicalHistoryItem, 'type' | 'text' | 'active' | 'reviewed'>;

export function saveHistory(id: string, values: HistoryValues, entryId?: string) {
  const base = `/patients/${id}/medical-history`;
  return writeJson(
    entryId ? `${base}/${entryId}` : base,
    entryId ? 'PUT' : 'POST',
    values,
    historyItem,
  );
}
