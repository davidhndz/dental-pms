import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';

export const perioTooth = z.object({
  tooth: z.number(),
  missing: z.boolean(),
  depths: z.array(z.number().nullable()),
  recession: z.array(z.number().nullable()),
  bleeding: z.array(z.boolean()),
  suppuration: z.array(z.boolean()),
  mobility: z.number().nullable(),
  furcation: z.number().nullable(),
});
export type PerioTooth = z.infer<typeof perioTooth>;

const summary = z.object({
  sitesMeasured: z.number(),
  sites4Plus: z.number(),
  sites5Plus: z.number(),
  bleedingSites: z.number(),
  bleedingPercent: z.number(),
  deepestPocket: z.number().nullable(),
});
export type PerioSummary = z.infer<typeof summary>;

const item = z.object({
  id: z.uuid(),
  examinedAt: z.string(),
  examinerName: z.string(),
  finalizedAt: z.string().nullable(),
  summary,
});
export type PerioExamItem = z.infer<typeof item>;

const exam = z.object({
  id: z.uuid(),
  patientId: z.uuid(),
  examinedAt: z.string(),
  examinerName: z.string(),
  finalizedAt: z.string().nullable(),
  finalizedByName: z.string().nullable(),
  notes: z.string().nullable(),
  version: z.uuid(),
  teeth: z.array(perioTooth),
  summary,
  previous: item.nullable(),
  previousTeeth: z.array(perioTooth),
});
export type PerioExam = z.infer<typeof exam>;

export const perioKeys = {
  list: (patientId: string) => ['perio', patientId] as const,
  exam: (id: string) => ['perio-exam', id] as const,
};

export const listPerioExams = (patientId: string, signal: AbortSignal) =>
  getJson(`/patients/${patientId}/perio-exams`, z.array(item), signal);
export const getPerioExam = (id: string, signal: AbortSignal) =>
  getJson(`/perio-exams/${id}`, exam, signal);
export const startPerioExam = (patientId: string) =>
  writeJson(`/patients/${patientId}/perio-exams`, 'POST', {}, exam);
export const savePerioExam = (
  id: string,
  expectedVersion: string,
  teeth: PerioTooth[],
  notes: string,
) =>
  writeJson(
    `/perio-exams/${id}`,
    'PUT',
    { expectedVersion, teeth, notes },
    z.object({ version: z.uuid(), summary }),
  );
export const finalizePerioExam = (id: string, expectedVersion: string) =>
  writeJson(`/perio-exams/${id}/finalize`, 'POST', { expectedVersion }, exam);

/** Site indexes: 0–2 facial distal, facial, facial mesial; 3–5 the same on the lingual side. */
export const siteNames = [
  'distofacial',
  'facial',
  'mesiofacial',
  'distolingual',
  'lingual',
  'mesiolingual',
];

/** Upper teeth read 1→16 left to right; lower teeth 32→17, as seen facing the patient. */
export const upperRow = Array.from({ length: 16 }, (_, index) => index + 1);
export const lowerRow = Array.from({ length: 16 }, (_, index) => 32 - index);

/** The sites of one side of a tooth in left-to-right screen order (distal sits toward the patient's midline-far side). */
export function displaySites(tooth: number, side: 'facial' | 'lingual') {
  const base = side === 'facial' ? 0 : 3;
  const distalFirst = tooth <= 8 || tooth >= 25;
  return distalFirst ? [base, base + 1, base + 2] : [base + 2, base + 1, base];
}

export type Cell = { tooth: number; site: number; row: 'UF' | 'UL' | 'LL' | 'LF' };

/**
 * The usual probing path: upper facial left to right, upper lingual back, lower lingual across, lower facial back.
 * Missing teeth are skipped.
 */
export function probingPath(teeth: PerioTooth[]): Cell[] {
  const missing = new Set(teeth.filter((tooth) => tooth.missing).map((tooth) => tooth.tooth));
  const row = (
    numbers: number[],
    side: 'facial' | 'lingual',
    name: Cell['row'],
    reverse: boolean,
  ) => {
    const cells = numbers
      .filter((tooth) => !missing.has(tooth))
      .flatMap((tooth) => displaySites(tooth, side).map((site) => ({ tooth, site, row: name })));
    return reverse ? cells.reverse() : cells;
  };
  return [
    ...row(upperRow, 'facial', 'UF', false),
    ...row(upperRow, 'lingual', 'UL', true),
    ...row(lowerRow, 'lingual', 'LL', true),
    ...row(lowerRow, 'facial', 'LF', false),
  ];
}
