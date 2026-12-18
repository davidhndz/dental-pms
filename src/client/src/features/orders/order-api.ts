import { z } from 'zod';
import { getJson, postFile, writeJson } from '../../lib/http';

const appliance = z.object({
  id: z.uuid(),
  name: z.string(),
  category: z.string(),
  material: z.string(),
  needsDesign: z.boolean(),
  totalMinutes: z.number(),
  version: z.uuid(),
  compatibilityTag: z.string(),
  setupMinutes: z.number(),
  printMinutes: z.number(),
  unloadMinutes: z.number(),
  postProcessMinutes: z.number(),
  deliveryBufferMinutes: z.number(),
});
const order = z.object({
  requirementId: z.uuid(),
  procedureName: z.string(),
  stage: z.string(),
  jobId: z.uuid().nullable(),
  jobVersion: z.uuid().nullable(),
  needsReprint: z.boolean(),
  problem: z.string().nullable(),
  readyAt: z.string().nullable(),
  neededBy: z.string().nullable(),
  fittingStart: z.string().nullable(),
  fittingStatus: z.string().nullable(),
});
const reprint = z.object({
  jobId: z.uuid(),
  scheduled: z.boolean(),
  reason: z.string().nullable(),
});
const scan = z.object({
  id: z.uuid(),
  fileName: z.string(),
  format: z.string(),
  sizeBytes: z.number(),
});
const slot = z.object({
  start: z.string(),
  end: z.string(),
  providerId: z.uuid(),
  providerName: z.string(),
  operatoryId: z.uuid(),
  operatoryName: z.string(),
});
const stage = z.object({
  name: z.string(),
  start: z.string(),
  end: z.string(),
  resource: z.string(),
});
const production = z.object({
  printer: z.string(),
  station: z.string(),
  start: z.string(),
  ready: z.string(),
  stages: z.array(stage),
});
const plan = z.object({
  id: z.uuid(),
  appliance: z.string(),
  neededBy: z.string().nullable(),
  production: production.nullable(),
  delivery: z.array(slot),
  risk: z.string().nullable(),
  summary: z.string(),
});
const confirmed = z.object({
  requirementId: z.uuid(),
  jobId: z.uuid(),
  appointmentId: z.uuid(),
  readyAt: z.string(),
  fittingStart: z.string(),
});

export type Appliance = z.infer<typeof appliance>;
export type ApplianceOrder = z.infer<typeof order>;
export type OrderPlan = z.infer<typeof plan>;
export type OrderConfirmation = z.infer<typeof confirmed>;
export type UploadedScan = z.infer<typeof scan>;

export function listAppliances(signal: AbortSignal) {
  return getJson('/appliances', z.array(appliance), signal);
}

export function uploadScan(patientId: string, file: File) {
  return postFile(
    `/patients/${patientId}/scans?fileName=${encodeURIComponent(file.name)}`,
    file,
    scan,
  );
}

export function planOrder(values: { treatmentItemId: string; scanId: string; neededBy?: string }) {
  return writeJson('/appliance-orders/plan', 'POST', values, plan);
}

export function confirmOrder(
  planId: string,
  values: { deliveryIndex: number; acceptRisk: boolean },
) {
  return writeJson(`/appliance-orders/${planId}/confirm`, 'POST', values, confirmed);
}

export function fileSize(bytes: number) {
  return bytes >= 1_000_000
    ? `${(bytes / 1_000_000).toFixed(1)} MB`
    : `${Math.ceil(bytes / 1000)} KB`;
}

export function listOrders(patientId: string, signal: AbortSignal) {
  return getJson(`/patients/${patientId}/appliance-orders`, z.array(order), signal);
}

export function reprintJob(jobId: string, version: string) {
  return writeJson(`/production/jobs/${jobId}/reprint`, 'POST', { version }, reprint);
}

export function saveAppliance(
  id: string,
  values: {
    version: string;
    material: string;
    compatibilityTag: string;
    setupMinutes: number;
    printMinutes: number;
    unloadMinutes: number;
    postProcessMinutes: number;
    deliveryBufferMinutes: number;
  },
) {
  return writeJson(
    `/appliances/${id}`,
    'PUT',
    values,
    z.object({ id: z.uuid(), version: z.uuid() }),
  );
}
