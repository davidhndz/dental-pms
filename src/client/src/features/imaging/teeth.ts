/**
 * Universal tooth numbering. Permanent teeth are 1 to 32. Primary teeth are the letters A to T, which the server
 * stores as 101 to 120 so every tooth is one number everywhere.
 */
const positions = [
  'central incisor',
  'lateral incisor',
  'canine',
  'first premolar',
  'second premolar',
  'first molar',
  'second molar',
  'third molar',
] as const;
const primaryPositions = [
  'central incisor',
  'lateral incisor',
  'canine',
  'first molar',
  'second molar',
] as const;

export type Dentition = 'Permanent' | 'Mixed' | 'Primary';

export const permanentUpper = Array.from({ length: 16 }, (_, index) => index + 1);
export const permanentLower = Array.from({ length: 16 }, (_, index) => 32 - index);
export const primaryUpper = Array.from({ length: 10 }, (_, index) => 101 + index);
export const primaryLower = Array.from({ length: 10 }, (_, index) => 120 - index);

export function isPrimary(tooth: number) {
  return tooth >= 101 && tooth <= 120;
}

export function isValidTooth(tooth: number) {
  return Number.isInteger(tooth) && ((tooth >= 1 && tooth <= 32) || isPrimary(tooth));
}

export function isUpper(tooth: number) {
  return (tooth >= 1 && tooth <= 16) || (tooth >= 101 && tooth <= 110);
}

/** Front teeth have an incisal edge instead of an occlusal surface. */
export function isAnterior(tooth: number) {
  return (
    (tooth >= 6 && tooth <= 11) ||
    (tooth >= 22 && tooth <= 27) ||
    (tooth >= 103 && tooth <= 108) ||
    (tooth >= 113 && tooth <= 118)
  );
}

/** "19" for a permanent tooth, "K" for a primary one. */
export function toothLabel(tooth: number): string {
  return isPrimary(tooth) ? String.fromCharCode(65 + tooth - 101) : String(tooth);
}

/** Reads "19" or "k" back into a tooth number, or undefined. */
export function parseTooth(text: string): number | undefined {
  const value = text.trim().toUpperCase();
  if (/^[A-T]$/.test(value)) return value.charCodeAt(0) - 65 + 101;
  const number = Number(value);
  return value && isValidTooth(number) && number <= 32 ? number : undefined;
}

/** The plain name of a tooth, such as "Lower left first molar" or "Upper right primary canine". */
export function toothName(tooth: number): string {
  if (isPrimary(tooth)) {
    const index = tooth - 101;
    const [jaw, side, position] =
      index < 5
        ? ['Upper', 'right', 4 - index]
        : index < 10
          ? ['Upper', 'left', index - 5]
          : index < 15
            ? ['Lower', 'left', 14 - index]
            : ['Lower', 'right', index - 15];
    return `${jaw} ${side} primary ${primaryPositions[position as number]}`;
  }
  if (!Number.isInteger(tooth) || tooth < 1 || tooth > 32) return `Tooth ${tooth}`;
  const [jaw, side, position] =
    tooth <= 8
      ? ['Upper', 'right', 8 - tooth]
      : tooth <= 16
        ? ['Upper', 'left', tooth - 9]
        : tooth <= 24
          ? ['Lower', 'left', 24 - tooth]
          : ['Lower', 'right', tooth - 25];
  return `${jaw} ${side} ${positions[position as number]}`;
}

/** The chart to open for a patient of this age: baby teeth under 6, mixed to 12, adult teeth after. */
export function dentitionFor(
  dateOfBirth: string | null | undefined,
  today = new Date(),
): Dentition {
  // A date of birth is a calendar date, so read it as local, not as midnight UTC.
  const parts = /^(\d{4})-(\d{2})-(\d{2})/.exec(dateOfBirth ?? '');
  if (!parts) return 'Permanent';
  const [year, month, day] = [Number(parts[1]), Number(parts[2]) - 1, Number(parts[3])];
  let age = today.getFullYear() - year;
  const birthday = new Date(today.getFullYear(), month, day);
  if (today < birthday) age -= 1;
  return age < 6 ? 'Primary' : age < 13 ? 'Mixed' : 'Permanent';
}
