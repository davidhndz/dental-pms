import { describe, expect, it } from 'vitest';
import { measureLabel, parseTeeth, seriesSlot } from './image-api';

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
