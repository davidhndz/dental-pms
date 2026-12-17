import { DateTime } from 'luxon';
import { weekdays, type WeeklyHours } from '../practice/practice-api';

/*
 * The calendar shows one column per provider or operatory. FullCalendar's resource views are a
 * paid feature, so each column is a day of a fixed virtual week and the real date is carried
 * separately. Only wall-clock time and column index survive the conversion; the server remains
 * the authority for the actual instant, hours and conflicts.
 */
const VIRTUAL_BASE = Date.UTC(2001, 0, 1);
const MILLISECONDS_PER_DAY = 86_400_000;
export const MAX_COLUMNS = 7;
export const SLOT_MINUTES = 15;

export type Interval = { start: number; end: number };

export function virtualStart(instant: string, columnIndex: number, timezone: string) {
  const local = DateTime.fromISO(instant, { zone: timezone });
  const day = DateTime.utc(2001, 1, 1 + columnIndex);
  return `${day.toISODate()}T${local.toFormat('HH:mm:ss')}`;
}

export function readVirtualStart(value: string) {
  const local = DateTime.fromISO(value, { setZone: true });
  const days =
    (Date.UTC(local.year, local.month - 1, local.day) - VIRTUAL_BASE) / MILLISECONDS_PER_DAY;
  return { columnIndex: Math.round(days), time: local.toFormat('HH:mm') };
}

export function virtualMinutes(startValue: string, endValue: string) {
  const start = DateTime.fromISO(startValue, { setZone: true });
  const end = DateTime.fromISO(endValue, { setZone: true });
  const wallClock = (value: DateTime) =>
    Date.UTC(value.year, value.month - 1, value.day, value.hour, value.minute);
  return Math.round((wallClock(end) - wallClock(start)) / 60_000);
}

export function toMinutes(time: string) {
  const [hours = 0, minutes = 0] = time.split(':').map(Number);
  return hours * 60 + minutes;
}

export function clock(minutes: number) {
  const hours = Math.floor(minutes / 60);
  return `${String(hours).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}:00`;
}

export function openIntervals(hours: WeeklyHours[], date: DateTime): Interval[] {
  const day = weekdays[date.weekday - 1];
  return hours
    .filter((item) => item.dayOfWeek === day)
    .map((item) => ({ start: toMinutes(item.localStart), end: toMinutes(item.localEnd) }))
    .sort((left, right) => left.start - right.start);
}

export function intersect(left: Interval[], right: Interval[]): Interval[] {
  const result: Interval[] = [];
  for (const first of left) {
    for (const second of right) {
      const start = Math.max(first.start, second.start);
      const end = Math.min(first.end, second.end);
      if (start < end) result.push({ start, end });
    }
  }
  return result.sort((a, b) => a.start - b.start);
}

export function closedIntervals(open: Interval[], from: number, to: number): Interval[] {
  const result: Interval[] = [];
  let cursor = from;
  for (const interval of open) {
    if (interval.start > cursor) result.push({ start: cursor, end: Math.min(interval.start, to) });
    cursor = Math.max(cursor, interval.end);
  }
  if (cursor < to) result.push({ start: cursor, end: to });
  return result.filter((item) => item.start < item.end);
}

const DEFAULT_RANGE = { start: 8 * 60, end: 17 * 60 };

/** Whole-hour axis bounds covering practice hours and any appointment outside them. */
export function axisRange(practiceOpen: Interval[], appointments: Interval[]): Interval {
  const spans = [...(practiceOpen.length ? practiceOpen : [DEFAULT_RANGE]), ...appointments];
  return {
    start: Math.floor(Math.min(...spans.map((item) => item.start)) / 60) * 60,
    end: Math.min(24 * 60, Math.ceil(Math.max(...spans.map((item) => item.end)) / 60) * 60),
  };
}

export function virtualDay(columnIndex: number) {
  return DateTime.utc(2001, 1, 1 + columnIndex).toISODate() ?? '2001-01-01';
}

/** Tints chosen to keep dark text readable; the border carries the provider identity. */
export const providerColors = [
  { background: '#e3f1ea', border: '#437b68' },
  { background: '#e5eefb', border: '#456ea1' },
  { background: '#f9edce', border: '#906321' },
  { background: '#f3e4f1', border: '#8a4f86' },
  { background: '#e6f0f2', border: '#3f7885' },
  { background: '#f6e6e2', border: '#a4533f' },
];

export function providerColor(index: number) {
  return providerColors[Math.max(index, 0) % providerColors.length] ?? providerColors[0]!;
}
