import type { QueryClient } from '@tanstack/react-query';
import { z } from 'zod';
import { toothSurface, type ToothSurface } from '../clinical/chart-api';
import { getJson, writeJson } from '../../lib/http';

const treatmentStatus = z.enum([
  'Proposed',
  'Accepted',
  'Scheduled',
  'Completed',
  'Declined',
  'Cancelled',
]);
const item = z.object({
  id: z.uuid(),
  procedureName: z.string(),
  durationMinutes: z.number(),
  status: treatmentStatus,
  version: z.uuid(),
  toothNumber: z.number().nullable(),
  surfaces: z.array(toothSurface),
  findingId: z.uuid().nullable(),
  quotedFee: z.string().nullable(),
  appointmentId: z.uuid().nullable(),
  catalogId: z.uuid(),
});
const plan = z.object({ id: z.uuid(), name: z.string(), items: z.array(item) });
const catalog = z.object({
  id: z.uuid(),
  code: z.string(),
  name: z.string(),
  fee: z.string(),
  durationMinutes: z.number(),
  requiresTooth: z.boolean(),
  requiresSurface: z.boolean(),
});
const worklistItem = z.object({
  id: z.uuid(),
  patientId: z.uuid(),
  patientName: z.string(),
  procedureName: z.string(),
  durationMinutes: z.number(),
});
const worklist = z.object({ items: z.array(worklistItem), hasMore: z.boolean() });

export type TreatmentItem = z.infer<typeof item>;
export type TreatmentPlan = z.infer<typeof plan>;
export type TreatmentWorklistItem = z.infer<typeof worklistItem>;
export type TreatmentDecision = 'accept' | 'decline' | 'cancel';

export const treatmentKeys = {
  plans: (patientId: string) => ['treatment-plans', patientId],
  worklist: ['treatment-worklist'],
};

export function listPlans(patientId: string, signal: AbortSignal) {
  return getJson(`/patients/${patientId}/treatment-plans`, z.array(plan), signal);
}

export function treatmentCatalog(signal: AbortSignal) {
  return getJson('/treatment-catalog', z.array(catalog), signal);
}

export function createPlan(patientId: string, name: string) {
  return writeJson('/treatment-plans', 'POST', { patientId, name }, plan);
}

export function proposeItem(
  planId: string,
  values: {
    catalogId: string;
    toothNumber: number | null;
    surfaces: ToothSurface[];
    findingId?: string;
  },
) {
  return writeJson(`/treatment-plans/${planId}/items`, 'POST', values, item);
}

export function recordDecision(treatment: TreatmentItem, decision: TreatmentDecision) {
  return writeJson(
    `/treatment-items/${treatment.id}/${decision}`,
    'POST',
    { expectedVersion: treatment.version },
    item,
  );
}

export function listUnscheduled(signal: AbortSignal, page: number, patientId?: string) {
  const parameters = new URLSearchParams({ page: String(page) });
  if (patientId) parameters.set('patientId', patientId);
  return getJson(`/treatment-items/unscheduled?${parameters}`, worklist, signal);
}

export async function schedulingChoices(signal: AbortSignal, patientId: string) {
  const items: TreatmentWorklistItem[] = [];
  for (let page = 1; ; page++) {
    const batch = await listUnscheduled(signal, page, patientId);
    items.push(...batch.items);
    if (!batch.hasMore) return items;
  }
}

export function treatmentBookingLink(
  patientId: string,
  item: Pick<TreatmentItem, 'id' | 'durationMinutes'>,
) {
  return `/schedule?${new URLSearchParams({ patient: patientId, treatment: item.id, minutes: String(item.durationMinutes) })}`;
}

export async function invalidateTreatment(client: QueryClient, patientId: string) {
  await Promise.all([
    client.invalidateQueries({ queryKey: treatmentKeys.plans(patientId) }),
    client.invalidateQueries({ queryKey: treatmentKeys.worklist }),
    client.invalidateQueries({ queryKey: ['chart', patientId] }),
    client.invalidateQueries({ queryKey: ['appointments'] }),
    client.invalidateQueries({ queryKey: ['dashboard'] }),
    client.invalidateQueries({ queryKey: ['patient-appointments', patientId] }),
  ]);
}
