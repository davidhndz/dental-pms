import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';

export const weekdays = [
  'Monday',
  'Tuesday',
  'Wednesday',
  'Thursday',
  'Friday',
  'Saturday',
  'Sunday',
] as const;

export const weeklyHours = z.object({
  dayOfWeek: z.enum(weekdays),
  localStart: z.string(),
  localEnd: z.string(),
});
const unavailable = z.object({ startAt: z.string(), endAt: z.string(), reason: z.string() });

const practice = z.object({
  name: z.string(),
  timezone: z.string(),
  phone: z.string().nullable(),
  email: z.string().nullable(),
  version: z.uuid(),
  hours: z.array(weeklyHours),
  dailyProductionGoal: z.number().nullable().optional(),
});

const availability = z.object({
  version: z.uuid(),
  hours: z.array(weeklyHours),
  exceptions: z.array(unavailable),
});

const directoryEntry = z.object({
  id: z.uuid(),
  version: z.uuid(),
  active: z.boolean(),
  name: z.string().optional(),
  displayName: z.string().optional(),
  staffId: z.uuid().optional(),
  resourceId: z.uuid().optional(),
  username: z.string().optional(),
  role: z.string().optional(),
  defaultDurationMinutes: z.number().optional(),
  color: z.string().nullable().optional(),
  code: z.string().optional(),
  fee: z.string().optional(),
  durationMinutes: z.number().optional(),
  requiresTooth: z.boolean().optional(),
  requiresSurface: z.boolean().optional(),
});

export type Directory = 'staff' | 'providers' | 'operatories' | 'appointment-types' | 'procedures';
export type DirectoryEntry = z.infer<typeof directoryEntry>;
export type Practice = z.infer<typeof practice>;
export type WeeklyHours = z.infer<typeof weeklyHours>;
export type UnavailablePeriod = z.infer<typeof unavailable>;
export type Availability = z.infer<typeof availability>;

export function readPractice(signal: AbortSignal) {
  return getJson('/practice', practice, signal);
}

export function savePractice(values: Omit<Practice, 'version'>, expectedVersion: string) {
  return writeJson(
    '/practice',
    'PUT',
    { ...values, hours: serializeHours(values.hours), expectedVersion },
    practice,
  );
}

export function readAvailability(resourceId: string, signal: AbortSignal) {
  return getJson(`/resources/${resourceId}/availability`, availability, signal);
}

export function saveAvailability(resourceId: string, values: Availability) {
  return writeJson(
    `/resources/${resourceId}/availability`,
    'PUT',
    {
      expectedVersion: values.version,
      hours: serializeHours(values.hours),
      exceptions: values.exceptions,
    },
    availability,
  );
}

function serializeHours(hours: WeeklyHours[]) {
  return hours.map((item) => ({
    ...item,
    localStart: item.localStart.length === 5 ? item.localStart + ':00' : item.localStart,
    localEnd: item.localEnd.length === 5 ? item.localEnd + ':00' : item.localEnd,
  }));
}

export function readDirectory(directory: Directory, signal: AbortSignal) {
  const path = directory === 'providers' ? '/providers?includeInactive=true' : `/${directory}`;
  return getJson(path, z.array(directoryEntry), signal);
}

export function saveDirectoryEntry(directory: Directory, values: object, entry?: DirectoryEntry) {
  return writeJson(
    entry ? `/${directory}/${entry.id}` : `/${directory}`,
    entry ? 'PUT' : 'POST',
    { ...values, expectedVersion: entry?.version },
    directoryEntry,
  );
}

const feeSchedule = z.object({
  id: z.uuid(),
  name: z.string(),
  active: z.boolean(),
  version: z.uuid(),
  entries: z.array(z.object({ procedureId: z.uuid(), fee: z.string() })),
});
export type FeeSchedule = z.infer<typeof feeSchedule>;
export const feeSchedulesKey = ['fee-schedules'];

export function loadFeeSchedules(signal: AbortSignal) {
  return getJson('/fee-schedules', z.array(feeSchedule), signal);
}

export function saveFeeSchedule(
  values: { name: string; active: boolean; entries: { procedureId: string; fee: string }[] },
  schedule?: FeeSchedule,
) {
  return writeJson(
    schedule ? `/fee-schedules/${schedule.id}` : '/fee-schedules',
    schedule ? 'PUT' : 'POST',
    { ...values, expectedVersion: schedule?.version },
    feeSchedule,
  );
}

export function assignFeeSchedule(patientId: string, feeScheduleId: string | null) {
  return writeJson(
    `/patients/${patientId}/fee-schedule`,
    'PUT',
    { feeScheduleId },
    z.object({ feeScheduleId: z.uuid().nullable() }),
  );
}
