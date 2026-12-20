import { isAnterior, isPrimary, isUpper, toothName } from '../imaging/teeth';
import type { Chart, ToothCondition, ToothSurface } from './chart-api';

/**
 * Pure helpers for the drawn tooth chart: the shape of each tooth (crown and roots) and what to draw on it.
 * Shapes are drawn for a lower tooth (crown on top, roots down) in a 40 x 90 box; upper teeth are mirrored.
 */
export type ToothKind = 'molar' | 'premolar' | 'canine' | 'incisor';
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

export const CERVIX = 38;
export const BOX = { width: 40, height: 90 };

export function toothKind(tooth: number): ToothKind {
  const name = toothName(tooth);
  if (name.includes('premolar')) return 'premolar';
  if (name.includes('molar')) return 'molar';
  if (name.includes('canine')) return 'canine';
  return 'incisor';
}

const crowns: Record<ToothKind, string> = {
  molar: 'M5 38 L4 16 Q4 7 10 7 Q13 3 16 6 Q20 2 24 6 Q27 3 30 7 Q36 7 36 16 L35 38 Z',
  premolar: 'M9 38 L8 16 Q8 7 14 7 Q20 1 26 7 Q32 7 32 16 L31 38 Z',
  canine: 'M10 38 L9 19 Q10 9 20 3 Q30 9 31 19 L30 38 Z',
  incisor: 'M12 38 L11 11 Q11 6 16 6 L24 6 Q29 6 29 11 L28 38 Z',
};

export function crownPath(tooth: number) {
  return crowns[toothKind(tooth)];
}

type Root = { cx: number; width: number; length: number };

/** The roots: three for upper molars, two for lower molars and upper first premolars, one otherwise. */
export function roots(tooth: number): Root[] {
  const kind = toothKind(tooth);
  const short = isPrimary(tooth) ? 0.7 : 1;
  const third = [1, 16, 17, 32].includes(tooth) ? 0.85 : 1;
  const scale = (list: Root[]) =>
    list.map((root) => ({ ...root, length: root.length * short * third }));
  if (kind === 'molar')
    return scale(
      isUpper(tooth)
        ? [
            { cx: 11, width: 8, length: 40 },
            { cx: 20, width: 8, length: 44 },
            { cx: 29, width: 8, length: 40 },
          ]
        : [
            { cx: 13, width: 10, length: 44 },
            { cx: 27, width: 10, length: 42 },
          ],
    );
  if (kind === 'premolar')
    return scale(
      tooth === 5 || tooth === 12
        ? [
            { cx: 15, width: 8, length: 44 },
            { cx: 25, width: 8, length: 44 },
          ]
        : [{ cx: 20, width: 12, length: 46 }],
    );
  if (kind === 'canine') return scale([{ cx: 20, width: 13, length: 49 }]);
  return scale([{ cx: 20, width: 10, length: 45 }]);
}

export function rootPath({ cx, width, length }: Root) {
  const left = cx - width / 2;
  const right = cx + width / 2;
  const tip = CERVIX + length;
  return `M${left} ${CERVIX} Q${left} ${CERVIX + length * 0.75} ${cx} ${tip} Q${right} ${CERVIX + length * 0.75} ${right} ${CERVIX} Z`;
}

export function canalPath({ cx, length }: Root) {
  return `M${cx} ${CERVIX - 6} L${cx} ${CERVIX + length - 4}`;
}

/** Which side of the drawing is mesial: towards the middle of the mouth, the centre of the chart. */
export function mesialOnRight(tooth: number) {
  // Patient right is drawn on the chart's left, so its mesial side faces right.
  if (isPrimary(tooth)) return (tooth >= 101 && tooth <= 105) || (tooth >= 116 && tooth <= 120);
  return (tooth >= 1 && tooth <= 8) || (tooth >= 25 && tooth <= 32);
}

/** The five-surface diagram's regions, in a 30 x 30 box. Facial is towards the outside of the chart. */
export function surfaceRegions(
  tooth: number,
): Record<'center' | 'mesial' | 'distal' | 'facial' | 'lingual', string> {
  const top = 'M0 0 L30 0 L21 9 L9 9 Z';
  const bottom = 'M0 30 L9 21 L21 21 L30 30 Z';
  const left = 'M0 0 L9 9 L9 21 L0 30 Z';
  const right = 'M30 0 L30 30 L21 21 L21 9 Z';
  const upper = isUpper(tooth);
  const mesialRight = mesialOnRight(tooth);
  return {
    center: 'M9 9 L21 9 L21 21 L9 21 Z',
    facial: upper ? top : bottom,
    lingual: upper ? bottom : top,
    mesial: mesialRight ? right : left,
    distal: mesialRight ? left : right,
  };
}

export function regionOf(
  surface: ToothSurface,
): 'center' | 'mesial' | 'distal' | 'facial' | 'lingual' {
  if (surface === 'Occlusal' || surface === 'Incisal') return 'center';
  return surface.toLowerCase() as 'mesial' | 'distal' | 'facial' | 'lingual';
}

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
