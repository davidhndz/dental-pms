import { describe, expect, it } from 'vitest';
import { packRows } from './calendar-layout';

describe('packRows', () => {
  it('keeps back-to-back spans on one row and moves overlapping spans to another', () => {
    const rows = packRows([
      { id: 'a', start: 0, end: 10 },
      { id: 'b', start: 10, end: 20 },
      { id: 'c', start: 5, end: 15 },
    ]);
    const rowOf = (id: string) => rows.find((entry) => entry.item.id === id)!.row;
    expect(rowOf('a')).toBe(0);
    expect(rowOf('b')).toBe(0);
    expect(rowOf('c')).toBe(1);
  });

  it('never puts overlapping spans in the same row', () => {
    const spans = Array.from({ length: 30 }, (_, index) => ({
      start: (index * 7) % 50,
      end: ((index * 7) % 50) + 11,
    }));
    const rows = packRows(spans);
    for (const left of rows)
      for (const right of rows)
        if (left !== right && left.row === right.row)
          expect(left.item.end <= right.item.start || right.item.end <= left.item.start).toBe(true);
  });
});
