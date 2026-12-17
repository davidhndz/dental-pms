import { DateTime } from 'luxon';
import { describe, expect, it } from 'vitest';
import {
  axisRange,
  closedIntervals,
  intersect,
  openIntervals,
  readVirtualStart,
  virtualMinutes,
  virtualStart,
} from './schedule-columns';

describe('virtual calendar columns', () => {
  it('keeps wall-clock time and column index through a round trip', () => {
    const value = virtualStart('2026-12-17T17:30:00Z', 2, 'America/Los_Angeles');
    expect(value).toBe('2001-01-03T09:30:00');
    expect(readVirtualStart(`${value}-08:00`)).toEqual({ columnIndex: 2, time: '09:30' });
  });

  it('measures a resized appointment in wall-clock minutes', () => {
    expect(virtualMinutes('2001-01-02T09:00:00-08:00', '2001-01-02T10:15:00-08:00')).toBe(75);
  });
});

describe('open and closed time', () => {
  const hours = [
    { dayOfWeek: 'Thursday' as const, localStart: '08:00:00', localEnd: '12:00:00' },
    { dayOfWeek: 'Thursday' as const, localStart: '13:00:00', localEnd: '17:00:00' },
    { dayOfWeek: 'Friday' as const, localStart: '09:00:00', localEnd: '15:00:00' },
  ];
  const thursday = DateTime.fromISO('2026-12-17');

  it('selects intervals by weekday', () => {
    expect(openIntervals(hours, thursday)).toEqual([
      { start: 480, end: 720 },
      { start: 780, end: 1020 },
    ]);
  });

  it('shades the gaps around open time', () => {
    expect(closedIntervals(openIntervals(hours, thursday), 420, 1080)).toEqual([
      { start: 420, end: 480 },
      { start: 720, end: 780 },
      { start: 1020, end: 1080 },
    ]);
    expect(closedIntervals([], 480, 600)).toEqual([{ start: 480, end: 600 }]);
  });

  it('intersects practice and provider hours', () => {
    expect(
      intersect(
        [{ start: 480, end: 1020 }],
        [
          { start: 600, end: 700 },
          { start: 900, end: 1200 },
        ],
      ),
    ).toEqual([
      { start: 600, end: 700 },
      { start: 900, end: 1020 },
    ]);
  });

  it('widens the axis to include appointments outside hours and defaults when closed', () => {
    expect(axisRange([{ start: 480, end: 1020 }], [{ start: 450, end: 500 }])).toEqual({
      start: 420,
      end: 1020,
    });
    expect(axisRange([], [])).toEqual({ start: 480, end: 1020 });
  });
});
