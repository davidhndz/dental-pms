import { describe, expect, it } from 'vitest';
import { measureLabel, parseTeeth, seriesRows, seriesSlot } from './image-api';

describe('X-ray helpers', () => {
  it('reads tooth lists and ranges, rejecting anything outside 1 to 32', () => {
    expect(parseTeeth('2-5, 30 28')).toEqual([2, 3, 4, 5, 28, 30]);
    expect(parseTeeth('')).toEqual([]);
    expect(parseTeeth('33')).toBeNull();
    expect(parseTeeth('5-2')).toBeNull();
  });

  it('measures in millimetres when the pixel size is known', () => {
    const line = { x1: 0, y1: 0, x2: 0.5, y2: 0 };
    expect(measureLabel(line, { width: 800, height: 600 }, 0.05)).toBe('20.0 mm');
    expect(measureLabel(line, { width: 800, height: 600 }, null)).toBe('400 px');
  });

  it('places images in the full-mouth series', () => {
    expect(seriesSlot({ kind: 'Panoramic', teeth: [] })).toBe('pano');
    expect(seriesSlot({ kind: 'Bitewing', teeth: [2, 3, 4, 5, 28, 29, 30, 31] })).toBe('bw-right');
    expect(seriesSlot({ kind: 'Bitewing', teeth: [12, 13, 14, 15, 18, 19, 20, 21] })).toBe(
      'bw-left',
    );
    expect(seriesSlot({ kind: 'Periapical', teeth: [18, 19, 20] })).toBe('pa-lower-left');
    expect(seriesSlot({ kind: 'Periapical', teeth: [7, 8, 9, 10] })).toBe('pa-upper-front');
    expect(seriesSlot({ kind: 'Periapical', teeth: [2, 3] })).toBe('pa-upper-right');
    expect(seriesSlot({ kind: 'Periapical', teeth: [29, 30, 31] })).toBe('pa-lower-right');
    expect(seriesSlot({ kind: 'Periapical', teeth: [24, 25] })).toBe('pa-lower-front');
  });
});

describe('full-mouth series rows', () => {
  it('mounts every periapical from the patient right to left, upper and lower', () => {
    const pa = (teeth: number[]) => ({ kind: 'Periapical' as const, teeth });
    const rows = seriesRows([
      pa([12, 13]),
      pa([2, 3, 4]),
      pa([7, 8, 9, 10]),
      pa([30, 31]),
      pa([18, 19]),
      pa([23, 24, 25, 26]),
      { kind: 'Bitewing' as const, teeth: [12, 13, 14, 15, 18, 19, 20, 21] },
    ]);
    expect(rows.upper.map((item) => item.teeth[0])).toEqual([2, 7, 12]);
    expect(rows.lower.map((item) => item.teeth[0])).toEqual([30, 23, 18]);
    expect(rows.bwLeft?.kind).toBe('Bitewing');
    expect(rows.bwRight).toBeUndefined();
    expect(rows.pano).toBeUndefined();
  });
});
