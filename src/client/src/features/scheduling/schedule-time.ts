import { DateTime } from 'luxon';
import type { VisitStatus } from './schedule-api';

export const statusLabel: Record<VisitStatus, string> = {
  Scheduled: 'Scheduled',
  CheckedIn: 'Checked in',
  InTreatment: 'In treatment',
  Completed: 'Completed',
  CheckedOut: 'Checked out',
  Cancelled: 'Cancelled',
  NoShow: 'No show',
};

export function dateTimeInput(instant: string, timezone: string) {
  return DateTime.fromISO(instant, { zone: timezone }).toFormat("yyyy-MM-dd'T'HH:mm");
}

export function resolveStart(value: string, timezone: string, original?: string) {
  if (original && dateTimeInput(original, timezone) === value) return original;

  const local = DateTime.fromISO(value, { zone: timezone });
  if (!local.isValid || local.toFormat("yyyy-MM-dd'T'HH:mm") !== value) {
    return null;
  }

  return local.getPossibleOffsets().length === 1 ? local.toISO() : null;
}

export function displayTime(instant: string, timezone: string) {
  return DateTime.fromISO(instant, { zone: timezone }).toLocaleString(DateTime.TIME_SIMPLE);
}

export function displayAppointmentDate(instant: string, timezone: string) {
  return DateTime.fromISO(instant, { zone: timezone }).toLocaleString(DateTime.DATETIME_MED);
}
