import { z } from 'zod';
import { getJson, post, writeJson } from '../../lib/http';
import { isAnterior } from '../imaging/teeth';

export const toothSurface = z.enum([
  'Mesial',
  'Distal',
  'Facial',
  'Lingual',
  'Occlusal',
  'Incisal',
]);
export const toothCondition = z.enum([
  'Decay',
  'ExistingRestoration',
  'Crown',
  'Missing',
  'Fracture',
  'Wear',
  'Watch',
  'Implant',
  'RootCanal',
  'Sealant',
]);
export type ToothCondition = z.infer<typeof toothCondition>;
export const conditionLabel: Record<ToothCondition, string> = {
  Decay: 'Decay',
  ExistingRestoration: 'Existing restoration',
  Crown: 'Crown',
  Missing: 'Missing',
  Fracture: 'Fracture',
  Wear: 'Wear',
  Watch: 'Watch',
  Implant: 'Implant',
  RootCanal: 'Root canal',
  Sealant: 'Sealant',
};
/** Conditions that cover the whole tooth, so they take no surfaces. */
export function wholeTooth(condition: ToothCondition | null | undefined) {
  return (
    condition === 'Crown' ||
    condition === 'Missing' ||
    condition === 'Implant' ||
    condition === 'RootCanal'
  );
}
/** A finding's title: its condition, or "Note" when the doctor only wrote a note about the tooth. */
export function findingTitle(condition: z.infer<typeof toothCondition> | null | undefined) {
  return condition ? conditionLabel[condition] : 'Note';
}
const finding = z.object({
  id: z.uuid(),
  toothNumber: z.number(),
  condition: toothCondition.nullable(),
  surfaces: z.array(toothSurface),
  note: z.string().nullable(),
  author: z.string(),
  recordedAt: z.string(),
  supersedesId: z.uuid().nullable(),
  resolved: z.boolean(),
  current: z.boolean(),
  imageId: z.uuid().nullish(),
  imageX: z.number().nullish(),
  imageY: z.number().nullish(),
});
const chart = z.object({
  examined: z.array(z.object({ number: z.number(), examinedAt: z.string() })),
  current: z.array(finding),
  history: z.array(finding),
  treatments: z.array(
    z.object({
      id: z.uuid(),
      number: z.number(),
      status: z.string(),
      procedureName: z.string(),
      procedureCode: z.string().default(''),
      surfaces: z.array(toothSurface).default([]),
    }),
  ),
});

export type Finding = z.infer<typeof finding>;
export type ToothSurface = z.infer<typeof toothSurface>;
export type FindingValues = Pick<
  Finding,
  'toothNumber' | 'condition' | 'surfaces' | 'note' | 'resolved'
> & { imageId?: string; imageX?: number; imageY?: number };

export type Chart = z.infer<typeof chart>;

export function chartHistory(patientId: string, tooth: number | undefined, signal: AbortSignal) {
  return getJson(`/patients/${patientId}/chart${tooth ? `?tooth=${tooth}` : ''}`, chart, signal);
}

export function recordFinding(patientId: string, values: FindingValues, previous?: string) {
  const path = previous ? `/findings/${previous}/amend` : `/patients/${patientId}/findings`;
  return writeJson(path, 'POST', values, finding);
}

export async function recordExam(patientId: string, tooth: number) {
  await post(`/patients/${patientId}/examinations`, { toothNumbers: [tooth] });
}

export function applicableSurfaces(number: number) {
  const anterior = isAnterior(number);
  return toothSurface.options.filter((surface) => surface !== (anterior ? 'Occlusal' : 'Incisal'));
}

const chartFlags = z.object({
  flags: z.array(toothCondition),
  all: z.array(toothCondition),
  version: z.uuid(),
});
export type ChartFlags = z.infer<typeof chartFlags>;
export const chartFlagsKey = ['chart-flags'] as const;

export function loadChartFlags(signal: AbortSignal) {
  return getJson('/chart/flags', chartFlags, signal);
}

export function saveChartFlags(flags: ToothCondition[], expectedVersion: string) {
  return writeJson('/practice/chart-flags', 'PUT', { flags, expectedVersion }, chartFlags);
}
