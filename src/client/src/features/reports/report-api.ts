import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';

export const attentionSchema = z.object({
  kind: z.string(),
  blocking: z.boolean(),
  title: z.string(),
  detail: z.string(),
  patientId: z.string().nullable(),
  patientName: z.string().nullable(),
  actionLabel: z.string(),
  actionLink: z.string(),
});
export type AttentionItem = z.infer<typeof attentionSchema>;

const totalsSchema = z.object({
  production: z.number(),
  collections: z.number(),
  adjustments: z.number(),
  visitsSeen: z.number(),
  collectionsByMethod: z.record(z.string(), z.number()),
});

export const closeDaySchema = z.object({
  day: z.string(),
  totals: totalsSchema,
  items: z.array(attentionSchema),
  closed: z
    .object({
      closedAt: z.string(),
      closedBy: z.string(),
      openItems: z.number(),
      note: z.string().nullable(),
      totals: totalsSchema,
    })
    .nullable(),
});
export type CloseDay = z.infer<typeof closeDaySchema>;

export const followUpSchema = z.object({
  key: z.string(),
  title: z.string(),
  why: z.string(),
  count: z.number(),
  amount: z.number().nullable(),
  rows: z.array(attentionSchema),
});
export type FollowUp = z.infer<typeof followUpSchema>;

export const reportKeys = {
  closeDay: (day: string) => ['close-day', day] as const,
  followUp: ['reports', 'follow-up'] as const,
};

export const getCloseDay = (day: string, signal?: AbortSignal) =>
  getJson(`/close-day?day=${encodeURIComponent(day)}`, closeDaySchema, signal);
export const closeDay = (day: string, note: string, acknowledgeOpenItems: boolean) =>
  writeJson(
    '/close-day',
    'POST',
    { day, note: note.trim() || null, acknowledgeOpenItems },
    closeDaySchema,
  );
export const getFollowUp = (signal?: AbortSignal) =>
  getJson('/reports/follow-up', z.array(followUpSchema), signal);

const money = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
export const formatMoney = (amount: number) => money.format(amount);

/** Splits the day's items into what stops a quiet close and what's for tomorrow. */
export function splitItems(items: AttentionItem[]) {
  return {
    today: items.filter((item) => item.blocking),
    later: items.filter((item) => !item.blocking),
  };
}
