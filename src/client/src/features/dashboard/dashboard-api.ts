import { z } from 'zod';
import { getJson } from '../../lib/http';
import { visitStatus } from '../scheduling/schedule-api';

const visit = z.object({
  id: z.uuid(),
  patientId: z.uuid(),
  patientName: z.string(),
  provider: z.string(),
  operatory: z.string(),
  scheduledStart: z.string(),
  scheduledEnd: z.string(),
  status: visitStatus,
  actualArrival: z.string().nullable(),
  actualStart: z.string().nullable(),
  actualEnd: z.string().nullable(),
});
const visitList = z.object({ count: z.number(), items: z.array(visit) });
const finance = z.object({
  production: z.string(),
  collections: z.string(),
  outstanding: z.string(),
  trend: z.array(z.object({ date: z.iso.date(), production: z.string(), collections: z.string() })),
});
const dashboard = z.object({
  date: z.iso.date(),
  today: z.iso.date(),
  timezone: z.string(),
  scheduled: visitList,
  waiting: visitList,
  inTreatment: visitList,
  completed: visitList,
  unscheduledCount: z.number(),
  unscheduled: z.array(
    z.object({
      id: z.uuid(),
      patientId: z.uuid(),
      patientName: z.string(),
      procedureName: z.string(),
      durationMinutes: z.number(),
    }),
  ),
  financial: finance.nullable(),
});

export type DashboardVisitList = z.infer<typeof visitList>;
export type DashboardFinance = z.infer<typeof finance>;

export function getDashboard(date: string | undefined, signal: AbortSignal) {
  const parameters = date ? `?${new URLSearchParams({ date })}` : '';
  return getJson(`/dashboard${parameters}`, dashboard, signal);
}
