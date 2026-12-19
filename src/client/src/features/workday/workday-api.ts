import { z } from 'zod';
import { getJson } from '../../lib/http';

const visit = z.object({
  id: z.uuid(),
  start: z.string(),
  type: z.string(),
  provider: z.string(),
});

export const patientSummary = z.object({
  id: z.uuid(),
  name: z.string(),
  age: z.number(),
  activeAlerts: z.number(),
  alertTexts: z.array(z.string()).nullable(),
  nextVisit: visit.nullable(),
  lastVisit: visit.nullable(),
  balance: z
    .object({ patientOwes: z.string(), insuranceExpected: z.string(), overdue: z.boolean() })
    .nullable(),
  insurance: z.array(z.string()),
  recallDue: z.string().nullable(),
  recallStatus: z.string().nullable(),
  openTreatmentCount: z.number(),
  openTreatmentTotal: z.string(),
  casesInProgress: z.number(),
});

const myDay = z.object({
  date: z.string(),
  greeting: z.string(),
  treating: z.boolean(),
  visits: z.array(
    z.object({
      id: z.uuid(),
      patientId: z.uuid(),
      patientName: z.string(),
      start: z.string(),
      end: z.string(),
      status: z.string(),
      type: z.string(),
      provider: z.string(),
      operatory: z.string(),
      activeAlerts: z.number(),
      examForMe: z.boolean(),
    }),
  ),
  tasks: z.array(
    z.object({
      kind: z.string(),
      title: z.string(),
      detail: z.string(),
      link: z.string(),
      priority: z.number(),
    }),
  ),
});

export type PatientSummary = z.infer<typeof patientSummary>;
export type MyDay = z.infer<typeof myDay>;

export const getPatientSummary = (id: string, signal: AbortSignal) =>
  getJson(`/patients/${id}/summary`, patientSummary, signal);
export const getMyDay = (signal: AbortSignal) => getJson('/my-day', myDay, signal);
