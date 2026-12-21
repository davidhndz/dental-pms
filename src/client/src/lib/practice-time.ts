import { Settings } from 'luxon';

/**
 * Times as the practice keeps them. The schedule already uses the practice's time zone; these helpers make every other
 * screen agree with it, so a visit at 9:00 AM reads 9:00 AM for someone signed in from another time zone too.
 */
let practiceZone: string | undefined;

/** Set from the staff session. Unknown or missing zones fall back to the browser's. */
export function setPracticeZone(zone: string | null | undefined) {
  if (!zone) return;
  try {
    new Intl.DateTimeFormat(undefined, { timeZone: zone });
    practiceZone = zone;
    // Luxon dates made without an explicit zone follow the practice too.
    Settings.defaultZone = zone;
  } catch {
    practiceZone = undefined;
  }
}

function format(value: string | number | Date, options: Intl.DateTimeFormatOptions) {
  return new Date(value).toLocaleString(undefined, { ...options, timeZone: practiceZone });
}

/** 9:30 AM */
export const practiceTime = (value: string | number | Date) =>
  format(value, { hour: 'numeric', minute: '2-digit' });

/** Dec 21, 2026: the one short date form every screen uses. */
export const practiceDate = (value: string | number | Date) =>
  format(value, { year: 'numeric', month: 'short', day: 'numeric' });

/** Dec 21, 2026, 9:30 AM */
export const practiceDateTime = (value: string | number | Date) =>
  format(value, {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
    hour: 'numeric',
    minute: '2-digit',
  });

/** Any other format, in the practice's zone. */
export const practiceFormat = (
  value: string | number | Date,
  options: Intl.DateTimeFormatOptions,
) => format(value, options);

/** A calendar day with no time (a birth date, a service date), "2026-12-21" shown as Dec 21, 2026 in any zone. */
export const calendarDate = (day: string) =>
  /^\d{4}-\d{2}-\d{2}$/.test(day)
    ? new Date(`${day}T12:00:00Z`).toLocaleDateString(undefined, {
        year: 'numeric',
        month: 'short',
        day: 'numeric',
        timeZone: 'UTC',
      })
    : day;
