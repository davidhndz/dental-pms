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

/** Find a time: which days and part of the day to look in, and over how many weeks. */
export type OpeningSearch = SlotSearch & {
  weekdays: number[];
  timeFrom?: string;
  timeTo?: string;
  from?: string;
  weeks: number;
};

/** Builds the query string for Find a time, so the rules can be tested without a server. */
export function openingQuery(search: OpeningSearch) {
  const parameters = new URLSearchParams({
    patientId: search.patientId,
    appointmentTypeId: search.appointmentTypeId,
    durationMinutes: String(search.durationMinutes),
    days: String(Math.min(60, search.weeks * 7)),
    limit: '45',
    perDay: '3',
  });
  if (search.providerId) parameters.set('providerId', search.providerId);
  if (search.operatoryId) parameters.set('operatoryId', search.operatoryId);
  if (search.weekdays.length && search.weekdays.length < 7)
    parameters.set('weekdays', [...search.weekdays].sort().join(','));
  if (search.timeFrom) parameters.set('timeFrom', search.timeFrom);
  if (search.timeTo) parameters.set('timeTo', search.timeTo);
  if (search.from) parameters.set('from', search.from);
  return parameters;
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
