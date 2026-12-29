import { DateTime } from 'luxon';
import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';
import { weeklyHours } from '../practice/practice-api';

export const visitStatus = z.enum([
  'Scheduled',
  'CheckedIn',
  'InTreatment',
  'Completed',
  'CheckedOut',
  'Cancelled',
  'NoShow',
]);
const option = z.object({ id: z.uuid(), name: z.string() });
export const appointment = z.object({
  confirmedAt: z.string().nullable().optional(),
  confirmedVia: z.string().nullable().optional(),
  exam: z
    .object({ providerId: z.uuid(), providerName: z.string(), start: z.string(), end: z.string() })
    .nullable()
    .optional(),
  treatments: z.array(
    z.object({
      id: z.uuid(),
      procedureName: z.string(),
      durationMinutes: z.number(),
      active: z.boolean(),
    }),
  ),
  id: z.uuid(),
  patientId: z.uuid(),
  patientName: z.string(),
  providerId: z.uuid(),
  providerName: z.string(),
  operatoryId: z.uuid(),
  operatoryName: z.string(),
  appointmentTypeId: z.uuid(),
  appointmentTypeName: z.string(),
  scheduledStart: z.string(),
  scheduledEnd: z.string(),
  status: visitStatus,
  actualArrival: z.string().nullable(),
  actualStart: z.string().nullable(),
  actualEnd: z.string().nullable(),
  actualCheckout: z.string().nullable(),
  cancellationReason: z.string().nullable(),
  version: z.uuid(),
  flags: z
    .object({
      newPatient: z.boolean(),
      alerts: z.number(),
      owes: z.boolean(),
      insuranceProblem: z.boolean(),
      intakeWaiting: z.boolean(),
    })
    .nullable()
    .optional(),
  production: z.number().optional(),
});
const options = z.object({
  timezone: z.string(),
  today: z.iso.date(),
  clinicalProviderId: z.uuid().nullable(),
  practiceHours: z.array(weeklyHours),
  providers: z.array(option.extend({ hours: z.array(weeklyHours) })),
  operatories: z.array(option),
  appointmentTypes: z.array(
    option.extend({ defaultDurationMinutes: z.number(), color: z.string().nullable().optional() }),
  ),
  dailyProductionGoal: z.number().nullable().optional(),
});
const appointmentPage = z.object({ items: z.array(appointment), hasMore: z.boolean() });

export type Appointment = z.infer<typeof appointment>;
export type ScheduleOptions = z.infer<typeof options>;
export type VisitStatus = z.infer<typeof visitStatus>;
export type AppointmentFields = Pick<
  Appointment,
  'patientId' | 'providerId' | 'operatoryId' | 'appointmentTypeId' | 'scheduledStart'
> & {
  durationMinutes: number;
  treatmentItemIds?: string[];
  examProviderId?: string | null;
  examOffsetMinutes?: number | null;
  examMinutes?: number | null;
};
export type VisitAction = 'check-in' | 'start' | 'complete' | 'check-out' | 'cancel' | 'no-show';

export function getScheduleOptions(signal: AbortSignal) {
  return getJson('/scheduling/options', options, signal);
}

export async function getAppointments(
  range: {
    from: string;
    to: string;
    providerId: string;
    operatoryId: string;
    includeOpenVisits: boolean;
  },
  signal: AbortSignal,
) {
  const parameters = new URLSearchParams({
    from: range.from,
    to: range.to,
    includeOpenVisits: String(range.includeOpenVisits),
  });
  if (range.providerId) parameters.set('providerId', range.providerId);
  if (range.operatoryId) parameters.set('operatoryId', range.operatoryId);
  const items: Appointment[] = [];
  for (let page = 1; ; page++) {
    parameters.set('page', String(page));
    const result = await getJson(`/appointments?${parameters}`, appointmentPage, signal);
    items.push(...result.items);
    if (!result.hasMore) return items;
  }
}

/** The doctor's exam inside a visit, as many minutes in as it is now, to send along when the visit is moved. */
export function examFields(item: Pick<Appointment, 'scheduledStart' | 'exam'>) {
  if (!item.exam) return {};
  const minutes = (from: string, to: string) =>
    Math.round((Date.parse(to) - Date.parse(from)) / 60_000);
  return {
    examProviderId: item.exam.providerId,
    examOffsetMinutes: minutes(item.scheduledStart, item.exam.start),
    examMinutes: minutes(item.exam.start, item.exam.end),
  };
}

export function saveAppointment(values: AppointmentFields, previous?: Appointment) {
  const path = previous ? `/appointments/${previous.id}` : '/appointments';
  return writeJson(
    path,
    previous ? 'PUT' : 'POST',
    { ...values, expectedVersion: previous?.version },
    appointment,
  );
}

export function changeVisit(item: Appointment, action: VisitAction, reason?: string) {
  return writeJson(
    `/appointments/${item.id}/${action}`,
    'POST',
    { expectedVersion: item.version, reason },
    appointment,
  );
}

export function getPatientAppointments(id: string, signal: AbortSignal) {
  return getJson(
    `/patients/${id}/appointments`,
    z.object({
      next: appointment.nullable(),
      recent: z.array(appointment),
    }),
    signal,
  );
}

const suggestedSlot = z.object({
  start: z.string(),
  end: z.string(),
  providerId: z.uuid(),
  providerName: z.string(),
  operatoryId: z.uuid(),
  operatoryName: z.string(),
});
export type SuggestedSlot = z.infer<typeof suggestedSlot>;
export type SlotSearch = {
  patientId: string;
  appointmentTypeId: string;
  durationMinutes: number;
  providerId: string;
  operatoryId: string;
};

/** Book a visit: which days and part of the day to look in, from when, and over how many days. */
export type OpeningSearch = SlotSearch & {
  weekdays: number[];
  timeFrom?: string;
  timeTo?: string;
  /** Practice-local start of the search, as an ISO time with offset. Leave it out to start now. */
  from?: string;
  days: number;
  /** Most times per day; null lists every opening (for one chosen day). */
  perDay?: number | null;
};

/** Builds the query string for the openings search, so the rules can be tested without a server. */
export function openingQuery(search: OpeningSearch) {
  const parameters = new URLSearchParams({
    patientId: search.patientId,
    appointmentTypeId: search.appointmentTypeId,
    durationMinutes: String(search.durationMinutes),
    days: String(Math.min(60, Math.max(1, search.days))),
    limit: search.perDay === null ? '60' : '45',
  });
  if (search.perDay !== null) parameters.set('perDay', String(search.perDay ?? 3));
  if (search.providerId) parameters.set('providerId', search.providerId);
  if (search.operatoryId) parameters.set('operatoryId', search.operatoryId);
  if (search.weekdays.length && search.weekdays.length < 7)
    parameters.set('weekdays', [...search.weekdays].sort().join(','));
  if (search.timeFrom) parameters.set('timeFrom', search.timeFrom);
  if (search.timeTo) parameters.set('timeTo', search.timeTo);
  if (search.from) parameters.set('from', search.from);
  return parameters;
}

/** When to look: soonest, a set time from today, a recall's due date, or one chosen day. */
export type WhenChoice = 'soonest' | '1w' | '2w' | '1m' | '3m' | '6m' | 'due' | 'date';

/** How many days one page of results covers before Later moves on. */
export const SEARCH_PAGE_DAYS = 21;

/**
 * The first day to search and how many days to cover. Dates are practice-local YYYY-MM-DD. A start in the past (an
 * overdue recall) starts today instead. One chosen day searches just that day.
 */
export function searchWindow(
  when: WhenChoice,
  today: string,
  page: number,
  dueOn?: string,
  date?: string,
): { start: string; days: number; oneDay: boolean } {
  const base = DateTime.fromISO(today);
  const offsets: Partial<Record<WhenChoice, object>> = {
    '1w': { weeks: 1 },
    '2w': { weeks: 2 },
    '1m': { months: 1 },
    '3m': { months: 3 },
    '6m': { months: 6 },
  };
  if (when === 'date') return { start: date ?? today, days: 1, oneDay: true };
  let first = base;
  if (when === 'due' && dueOn) first = DateTime.fromISO(dueOn);
  else if (offsets[when]) first = base.plus(offsets[when]);
  if (first < base) first = base;
  const start = first.plus({ days: page * SEARCH_PAGE_DAYS }).toISODate() ?? today;
  return { start, days: SEARCH_PAGE_DAYS, oneDay: false };
}

/** The search start to send: nothing for today (search from now), else midnight of that day in the practice. */
export function startParam(start: string, today: string, zone: string) {
  return start <= today
    ? undefined
    : (DateTime.fromISO(start, { zone }).startOf('day').toISO() ?? undefined);
}

const openDays = z.object({
  days: z.array(z.object({ date: z.iso.date(), openings: z.number().int() })),
});

/** How many start times are open on each day, for shading the month calendar. */
export async function findOpenDays(search: OpeningSearch, signal: AbortSignal) {
  const query = openingQuery({ ...search, perDay: null });
  query.delete('limit');
  query.delete('operatoryId');
  query.set('days', String(Math.min(42, search.days)));
  const result = await getJson(`/availability/days?${query}`, openDays, signal);
  return new Map(result.days.map((item) => [item.date, item.openings]));
}

export async function findOpenings(search: OpeningSearch, signal: AbortSignal) {
  const result = await getJson(
    `/availability/next?${openingQuery(search)}`,
    z.object({ slots: z.array(suggestedSlot) }),
    signal,
  );
  return result.slots;
}

export const scheduleBlock = z.object({
  id: z.uuid(),
  providerId: z.uuid().nullable(),
  operatoryId: z.uuid().nullable(),
  start: z.string(),
  end: z.string(),
  reason: z.string(),
});
export type ScheduleBlock = z.infer<typeof scheduleBlock>;

export const getBlocks = (from: string, to: string, signal: AbortSignal) =>
  getJson(
    `/schedule/blocks?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`,
    z.array(scheduleBlock),
    signal,
  );

export async function getNextAvailable(search: SlotSearch, signal: AbortSignal) {
  const parameters = new URLSearchParams({
    patientId: search.patientId,
    appointmentTypeId: search.appointmentTypeId,
    durationMinutes: String(search.durationMinutes),
    limit: '5',
  });
  if (search.providerId) parameters.set('providerId', search.providerId);
  if (search.operatoryId) parameters.set('operatoryId', search.operatoryId);
  const result = await getJson(
    `/availability/next?${parameters}`,
    z.object({ slots: z.array(suggestedSlot) }),
    signal,
  );
  return result.slots;
}
