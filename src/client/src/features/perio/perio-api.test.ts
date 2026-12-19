import { describe, expect, it } from 'vitest';
import { displaySites, probingPath, type PerioTooth } from './perio-api';

const blank = (tooth: number, missing = false): PerioTooth => ({
  tooth,
  missing,
  depths: Array(6).fill(null),
  recession: Array(6).fill(null),
  bleeding: Array(6).fill(false),
  suppuration: Array(6).fill(false),
  mobility: null,
  furcation: null,
});

describe('probing path', () => {
  it('covers six sites per present tooth and starts at tooth 1 distofacial', () => {
    const teeth = Array.from({ length: 32 }, (_, index) => blank(index + 1, index + 1 === 16));
    const path = probingPath(teeth);
    expect(path).toHaveLength(31 * 6);
    expect(path[0]).toEqual({ tooth: 1, site: 0, row: 'UF' });
    expect(path.some((cell) => cell.tooth === 16)).toBe(false);
    // Upper lingual starts back at the last upper tooth present.
    expect(path[15 * 3]).toMatchObject({ tooth: 15, row: 'UL' });
  });

  it('puts the distal site toward the outside of each side of the arch', () => {
    expect(displaySites(3, 'facial')).toEqual([0, 1, 2]);
    expect(displaySites(14, 'facial')).toEqual([2, 1, 0]);
    expect(displaySites(30, 'lingual')).toEqual([3, 4, 5]);
    expect(displaySites(19, 'lingual')).toEqual([5, 4, 3]);
  });
});
