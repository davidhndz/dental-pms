import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';

const suggestionSchema = z.object({
  patientId: z.string(),
  name: z.string(),
  patientNumber: z.string(),
  birthDate: z.string(),
  score: z.number(),
  why: z.string(),
  appointmentId: z.string().nullable(),
  appointmentLabel: z.string().nullable(),
});
export type InboxSuggestion = z.infer<typeof suggestionSchema>;

export const inboxItemSchema = z.object({
  id: z.string(),
  source: z.string(),
  scannerName: z.string(),
  typedName: z.string(),
  typedBirthDate: z.string().nullable(),
  arch: z.string().nullable(),
  fileName: z.string(),
  format: z.enum(['stl', 'ply', 'obj']),
  sizeBytes: z.number(),
  scannedAt: z.string(),
  receivedAt: z.string(),
  status: z.enum(['Waiting', 'Filed', 'Discarded']),
  reason: z.string().nullable(),
  confidence: z.number(),
  autoFiled: z.boolean(),
  duplicateOfScanId: z.string().nullable(),
  filedPatientId: z.string().nullable(),
  filedPatientName: z.string().nullable(),
  filedBy: z.string().nullable(),
  filedAt: z.string().nullable(),
  suggestions: z.array(suggestionSchema),
  version: z.string(),
});
export type InboxItem = z.infer<typeof inboxItemSchema>;

export const scanInboxKeys = {
  all: ['scan-inbox'] as const,
  summary: ['scan-inbox', 'summary'] as const,
};

export const getScanInbox = (signal?: AbortSignal) =>
  getJson('/scan-inbox', z.array(inboxItemSchema), signal);
export const getScanInboxSummary = (signal?: AbortSignal) =>
  getJson('/scan-inbox/summary', z.object({ waiting: z.number() }), signal);
export const fileInboxScan = (item: InboxItem, patientId: string, appointmentId: string | null) =>
  writeJson(
    `/scan-inbox/${item.id}/file`,
    'POST',
    { expectedVersion: item.version, patientId, appointmentId },
    inboxItemSchema,
  );
export const discardInboxScan = (item: InboxItem) =>
  writeJson(
    `/scan-inbox/${item.id}/discard`,
    'POST',
    { expectedVersion: item.version },
    inboxItemSchema,
  );
export const simulateScan = () => writeJson('/scan-inbox/simulate', 'POST', {}, inboxItemSchema);

/** Words for a match score, so staff never read a raw number. */
export function matchStrength(score: number): string {
  if (score >= 90) return 'Strong match';
  if (score >= 60) return 'Possible match';
  return 'Weak match';
}
