import { describe, expect, it } from 'vitest';
import { dentitionFor, isAnterior, isUpper, parseTooth, toothLabel, toothName } from './teeth';

describe('toothName', () => {
  it('names teeth in every quadrant of the Universal system', () => {
    expect(toothName(1)).toBe('Upper right third molar');
    expect(toothName(8)).toBe('Upper right central incisor');
    expect(toothName(9)).toBe('Upper left central incisor');
    expect(toothName(14)).toBe('Upper left first molar');
    expect(toothName(19)).toBe('Lower left first molar');
    expect(toothName(24)).toBe('Lower left central incisor');
    expect(toothName(25)).toBe('Lower right central incisor');
    expect(toothName(30)).toBe('Lower right first molar');
  });

  it('names primary teeth A to T', () => {
    expect(toothName(101)).toBe('Upper right primary second molar');
    expect(toothName(105)).toBe('Upper right primary central incisor');
    expect(toothName(106)).toBe('Upper left primary central incisor');
    expect(toothName(110)).toBe('Upper left primary second molar');
    expect(toothName(111)).toBe('Lower left primary second molar');
    expect(toothName(115)).toBe('Lower left primary central incisor');
    expect(toothName(116)).toBe('Lower right primary central incisor');
    expect(toothName(120)).toBe('Lower right primary second molar');
  });

  it('falls back to the number outside the chart', () => {
    expect(toothName(0)).toBe('Tooth 0');
    expect(toothName(33)).toBe('Tooth 33');
  });
});

describe('tooth labels', () => {
  it('shows primary teeth as letters and reads them back', () => {
    expect(toothLabel(19)).toBe('19');
    expect(toothLabel(101)).toBe('A');
    expect(toothLabel(120)).toBe('T');
    expect(parseTooth('k')).toBe(111);
    expect(parseTooth('30')).toBe(30);
    expect(parseTooth('33')).toBeUndefined();
    expect(parseTooth('U')).toBeUndefined();
  });

  it('knows the arch and the front teeth', () => {
    expect(isUpper(16)).toBe(true);
    expect(isUpper(110)).toBe(true);
    expect(isUpper(111)).toBe(false);
    expect(isAnterior(8)).toBe(true);
    expect(isAnterior(103)).toBe(true);
    expect(isAnterior(101)).toBe(false);
  });
});

describe('dentitionFor', () => {
  const today = new Date(2026, 11, 18);
  it('opens baby, mixed or adult teeth by age', () => {
    expect(dentitionFor('2023-01-01', today)).toBe('Primary');
    expect(dentitionFor('2018-06-01', today)).toBe('Mixed');
    expect(dentitionFor('2013-12-19', today)).toBe('Mixed');
    expect(dentitionFor('2013-12-18', today)).toBe('Permanent');
    expect(dentitionFor(null, today)).toBe('Permanent');
  });
});
