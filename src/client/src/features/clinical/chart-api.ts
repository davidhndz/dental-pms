import { z } from 'zod';
import { getJson, post, writeJson } from '../../lib/http';

export const toothSurface = z.enum([
  'Mesial',
  'Distal',
  'Facial',
  'Lingual',
  'Occlusal',
  'Incisal',
]);
export const toothCondition = z.enum(['Decay', 'ExistingRestoration', 'Crown', 'Missing']);
export const conditionLabel = {
  Decay: 'Decay',
  ExistingRestoration: 'Existing restoration',
  Crown: 'Crown',
  Missing: 'Missing',
};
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
});
const chart = z.object({
  examined: z.array(z.object({ number: z.number(), examinedAt: z.string() })),
  current: z.array(finding),
  history: z.array(finding),
  treatments: z.array(
    z.object({ id: z.uuid(), number: z.number(), status: z.string(), procedureName: z.string() }),
  ),
});

export type Finding = z.infer<typeof finding>;
export type ToothSurface = z.infer<typeof toothSurface>;
export type FindingValues = Pick<
  Finding,
  'toothNumber' | 'condition' | 'surfaces' | 'note' | 'resolved'
>;

export function chartHistory(patientId: string, tooth: number, signal: AbortSignal) {
  return getJson(`/patients/${patientId}/chart?tooth=${tooth}`, chart, signal);
}

export function recordFinding(patientId: string, values: FindingValues, previous?: string) {
  const path = previous ? `/findings/${previous}/amend` : `/patients/${patientId}/findings`;
  return writeJson(path, 'POST', values, finding);
}

export async function recordExam(patientId: string, tooth: number) {
  await post(`/patients/${patientId}/examinations`, { toothNumbers: [tooth] });
}

export function applicableSurfaces(number: number) {
  const anterior = (number >= 6 && number <= 11) || (number >= 22 && number <= 27);
  return toothSurface.options.filter((surface) => surface !== (anterior ? 'Occlusal' : 'Incisal'));
}
