import { describe, expect, it } from 'vitest';
import {
  marksFor,
  mesialOnRight,
  procedureMark,
  roots,
  surfaceRegions,
  toothKind,
} from './tooth-drawing';

describe('tooth drawing', () => {
  it('gives each tooth the right shape and number of roots', () => {
    expect(toothKind(3)).toBe('molar');
    expect(roots(3)).toHaveLength(3);
    expect(roots(19)).toHaveLength(2);
    expect(roots(5)).toHaveLength(2);
    expect(roots(4)).toHaveLength(1);
    expect(toothKind(6)).toBe('canine');
    expect(toothKind(8)).toBe('incisor');
  });

  it('puts mesial towards the middle of the chart', () => {
    expect(mesialOnRight(3)).toBe(true);
    expect(mesialOnRight(14)).toBe(false);
    expect(mesialOnRight(19)).toBe(false);
    expect(mesialOnRight(30)).toBe(true);
    expect(surfaceRegions(3).facial).toMatch(/^M0 0/);
    expect(surfaceRegions(19).facial).toMatch(/^M0 30/);
  });

  it('reads CDT codes and names into what to draw', () => {
    expect(procedureMark('D2740', 'Crown')).toBe('crown');
    expect(procedureMark('D2392', 'Composite')).toBe('surfaces');
    expect(procedureMark('D3330', 'Molar root canal')).toBe('rootCanal');
    expect(procedureMark('D7140', 'Extraction')).toBe('extraction');
    expect(procedureMark('D6010', 'Implant body')).toBe('implant');
    expect(procedureMark('', 'Chairside crown or bridge')).toBe('crown');
    expect(procedureMark('D0150', 'Exam')).toBeNull();
  });

  it('draws findings and treatment with their own colours', () => {
    const marks = marksFor(19, {
      current: [
        {
          id: '1',
          toothNumber: 19,
          condition: 'Decay',
          surfaces: ['Mesial', 'Occlusal'],
          note: null,
          author: 'A',
          recordedAt: '',
          supersedesId: null,
          resolved: false,
          current: true,
        },
        {
          id: '2',
          toothNumber: 19,
          condition: null,
          surfaces: [],
          note: 'Check',
          author: 'A',
          recordedAt: '',
          supersedesId: null,
          resolved: false,
          current: true,
        },
      ],
      treatments: [
        {
          id: '3',
          number: 19,
          status: 'Accepted',
          procedureName: 'Crown',
          procedureCode: 'D2740',
          surfaces: [],
        },
        {
          id: '4',
          number: 19,
          status: 'Completed',
          procedureName: 'Composite',
          procedureCode: 'D2391',
          surfaces: [],
        },
      ],
    });
    expect(marks.map((mark) => [mark.kind, mark.tone])).toEqual([
      ['crown', 'planned'],
      ['surfaces', 'problem'],
      ['note', 'watch'],
      ['surfaces', 'existing'],
    ]);
    expect(marks[3].surfaces).toEqual(['Occlusal']);
  });
});
