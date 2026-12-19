import { describe, expect, it } from 'vitest';
import { conditionColor, fitDistance, isClick, scanFormat, toothArch } from './scan-math';

describe('scan viewer helpers', () => {
  it('fits the whole scan in view, further away on a narrow screen', () => {
    const wide = fitDistance(20, 35, 16 / 9);
    const tall = fitDistance(20, 35, 9 / 16);
    expect(wide).toBeGreaterThan(20);
    expect(tall).toBeGreaterThan(wide);
    expect(fitDistance(40, 35, 1)).toBeCloseTo(fitDistance(20, 35, 1) * 2);
  });

  it('tells a click from an orbit drag', () => {
    const down = { x: 100, y: 100, time: 0 };
    expect(isClick(down, { x: 103, y: 102, time: 150 })).toBe(true);
    expect(isClick(down, { x: 140, y: 100, time: 150 })).toBe(false);
    expect(isClick(down, { x: 100, y: 100, time: 900 })).toBe(false);
  });

  it('reads the mesh format from the file name', () => {
    expect(scanFormat('Upper Jaw.STL')).toBe('stl');
    expect(scanFormat('scan.ply')).toBe('ply');
    expect(scanFormat('model.obj')).toBe('obj');
    expect(scanFormat('notes.pdf')).toBeNull();
  });

  it('colours pins by condition and knows the arch of each tooth number', () => {
    expect(conditionColor('Decay')).not.toBe(conditionColor('Crown'));
    expect(conditionColor(null)).toBe('#5d6f99');
    expect(toothArch(16)).toBe('upper');
    expect(toothArch(17)).toBe('lower');
  });
});
