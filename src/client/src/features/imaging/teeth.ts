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

/** The plain name of a Universal tooth number (1 to 32), such as "Lower left first molar". */
export function toothName(tooth: number): string {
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
