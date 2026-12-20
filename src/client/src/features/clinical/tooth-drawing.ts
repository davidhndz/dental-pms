import { isAnterior } from '../imaging/teeth';
import type { Chart, ToothCondition, ToothSurface } from './chart-api';

/**
 * Pure helpers for the tooth chart: what to draw on each tooth, from its findings and its treatment.
 */
export type Tone = 'problem' | 'existing' | 'planned' | 'watch';
export type MarkKind =
  | 'surfaces'
  | 'crown'
  | 'rootCanal'
  | 'implant'
  | 'missing'
  | 'extraction'
  | 'sealant'
  | 'fracture'
  | 'wear'
  | 'watch'
  | 'note';
export type Mark = { kind: MarkKind; surfaces: ToothSurface[]; tone: Tone; label: string };

const findingMarks: Record<ToothCondition, { kind: MarkKind; tone: Tone }> = {
  Decay: { kind: 'surfaces', tone: 'problem' },
  ExistingRestoration: { kind: 'surfaces', tone: 'existing' },
  Crown: { kind: 'crown', tone: 'existing' },
  Missing: { kind: 'missing', tone: 'existing' },
  Fracture: { kind: 'fracture', tone: 'problem' },
  Wear: { kind: 'wear', tone: 'watch' },
  Watch: { kind: 'watch', tone: 'watch' },
  Implant: { kind: 'implant', tone: 'existing' },
  RootCanal: { kind: 'rootCanal', tone: 'existing' },
  Sealant: { kind: 'sealant', tone: 'existing' },
};

/** What a procedure looks like on the chart, from its CDT code, falling back to its name. */
export function procedureMark(code: string, name: string): MarkKind | null {
  const number = Number(code.replace(/^D/i, ''));
  if (Number.isFinite(number) && code) {
    if (number === 1351 || number === 1352) return 'sealant';
    if ((number >= 2140 && number <= 2394) || (number >= 2510 && number <= 2664)) return 'surfaces';
    if (
      (number >= 2710 && number <= 2799) ||
      (number >= 6058 && number <= 6067) ||
      (number >= 6205 && number <= 6794)
    )
      return 'crown';
    if (number >= 3310 && number <= 3348) return 'rootCanal';
    if (number === 6010 || number === 6013) return 'implant';
    if (number >= 7111 && number <= 7250) return 'extraction';
  }
  const text = name.toLowerCase();
  if (text.includes('sealant')) return 'sealant';
  if (text.includes('root canal')) return 'rootCanal';
  if (text.includes('implant') && !text.includes('crown')) return 'implant';
  if (text.includes('extract')) return 'extraction';
  if (text.includes('crown') || text.includes('bridge') || text.includes('onlay')) return 'crown';
  if (text.includes('filling') || text.includes('composite') || text.includes('amalgam'))
    return 'surfaces';
  return null;
}

/** Everything to draw on one tooth, from its current findings and its planned and completed treatment. */
export function marksFor(tooth: number, chart: Pick<Chart, 'current' | 'treatments'>): Mark[] {
  const marks: Mark[] = [];
  for (const finding of chart.current.filter((item) => item.toothNumber === tooth)) {
    if (!finding.condition) {
      marks.push({ kind: 'note', surfaces: [], tone: 'watch', label: 'Note' });
      continue;
    }
    const { kind, tone } = findingMarks[finding.condition];
    marks.push({
      kind,
      tone,
      surfaces: surfacesOrDefault(kind, finding.surfaces, tooth),
      label: finding.condition,
    });
  }
  for (const treatment of chart.treatments.filter((item) => item.number === tooth)) {
    const kind = procedureMark(treatment.procedureCode, treatment.procedureName);
    if (!kind) continue;
    marks.push({
      kind,
      tone: treatment.status === 'Completed' ? 'existing' : 'planned',
      surfaces: surfacesOrDefault(kind, treatment.surfaces, tooth),
      label: treatment.procedureName,
    });
  }
  // Whole-tooth work first, so fillings and decay on its surfaces stay visible on top of a crown.
  const whole = (mark: Mark) => (mark.kind === 'crown' || mark.kind === 'implant' ? 0 : 1);
  return marks.sort((a, b) => whole(a) - whole(b));
}

function surfacesOrDefault(
  kind: MarkKind,
  surfaces: ToothSurface[],
  tooth: number,
): ToothSurface[] {
  if (kind === 'sealant') return ['Occlusal'];
  if (kind !== 'surfaces' || surfaces.length) return surfaces;
  return [isAnterior(tooth) ? 'Incisal' : 'Occlusal'];
}

/** A tooth that is gone, or is going: drawn faded with a cross. */
export function isGone(marks: Mark[]) {
  return marks.some(
    (mark) => mark.kind === 'missing' || (mark.kind === 'extraction' && mark.tone === 'existing'),
  );
}
