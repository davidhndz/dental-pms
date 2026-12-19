import { describe, expect, it } from 'vitest';
import { toothName } from './teeth';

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

  it('falls back to the number outside 1 to 32', () => {
    expect(toothName(0)).toBe('Tooth 0');
    expect(toothName(33)).toBe('Tooth 33');
  });
});
