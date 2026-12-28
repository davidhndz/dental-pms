import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';

const bookedVisit = z.object({ id: z.uuid(), start: z.string(), type: z.string() });
export const patientRecall = z.object({
  id: z.uuid(),
  recallTypeId: z.uuid(),
  name: z.string(),
  intervalMonths: z.number(),
  dueOn: z.iso.date(),
  lastDoneOn: z.iso.date().nullable(),
  paused: z.boolean(),
  note: z.string().nullable(),
  status: z.string(),
  appointmentTypeId: z.uuid().nullable(),
  nextVisit: bookedVisit.nullable(),
});
const recallRow = z.object({
  patientId: z.uuid(),
  patientName: z.string(),
  phone: z.string().nullable(),
  recallName: z.string(),
  recallTypeId: z.uuid(),
  dueOn: z.iso.date(),
  lastDoneOn: z.iso.date().nullable(),
  status: z.string(),
  daysOverdue: z.number(),
  nextVisit: bookedVisit.nullable(),
  appointmentTypeId: z.uuid().nullable(),
});
const recallType = z.object({
  id: z.uuid(),
  name: z.string(),
  intervalMonths: z.number(),
  codes: z.array(z.string()),
  appointmentTypeId: z.uuid().nullable(),
  active: z.boolean(),
  version: z.uuid(),
});

export type PatientRecall = z.infer<typeof patientRecall>;
export type RecallRow = z.infer<typeof recallRow>;
export type RecallType = z.infer<typeof recallType>;

export const recallKeys = {
  patient: (id: string) => ['recalls', 'patient', id],
  list: (days: number, booked: boolean) => ['recalls', 'list', days, booked],
  types: ['recall-types'],
};

export const loadPatientRecalls = (id: string, signal: AbortSignal) =>
  getJson(`/patients/${id}/recalls`, z.array(patientRecall), signal);
export const loadRecallList = (days: number, booked: boolean, signal: AbortSignal) =>
  getJson(`/recalls?days=${days}&includeBooked=${booked}`, z.array(recallRow), signal);
export const loadRecallTypes = (signal: AbortSignal) =>
  getJson('/recall-types', z.array(recallType), signal);

export const setPatientRecall = (
  patientId: string,
  typeId: string,
  values: { dueOn: string; paused: boolean; note: string | null },
) => writeJson(`/patients/${patientId}/recalls/${typeId}`, 'PUT', values, z.array(patientRecall));

export const saveRecallType = (
  values: {
    name: string;
    intervalMonths: number;
    codes: string;
    appointmentTypeId: string | null;
    active: boolean;
  },
  previous?: RecallType,
) =>
  writeJson(
    previous ? `/recall-types/${previous.id}` : '/recall-types',
    previous ? 'PUT' : 'POST',
    { ...values, version: previous?.version ?? null },
    recallType,
  );

/** A booking link that opens Book a visit with the patient and visit type ready, searching from the due date. */
export function recallBookingLink(
  patientId: string,
  appointmentTypeId: string | null,
  dueOn?: string,
) {
  const params = new URLSearchParams({ patient: patientId });
  if (appointmentTypeId) params.set('type', appointmentTypeId);
  if (dueOn) params.set('due', dueOn);
  return `/schedule?${params}`;
}
