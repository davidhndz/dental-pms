import { z } from 'zod';
import { getJson, post, writeJson } from '../../lib/http';

const message = z.object({
  id: z.uuid(),
  direction: z.enum(['Outbound', 'Inbound']),
  channel: z.string(),
  kind: z.string(),
  body: z.string(),
  at: z.string(),
  status: z.string(),
  sentBy: z.string().nullable(),
  unread: z.boolean(),
});
const preference = z.object({
  textConsent: z.boolean(),
  emailConsent: z.boolean(),
  textOptedOutAt: z.string().nullable(),
  source: z.string().nullable(),
  updatedAt: z.string().nullable(),
  textBlocked: z.string().nullable(),
  emailBlocked: z.string().nullable(),
});
const thread = z.object({
  patientId: z.uuid(),
  patientName: z.string(),
  phone: z.string().nullable(),
  preference,
  messages: z.array(message),
  nextVisit: z
    .object({
      id: z.uuid(),
      start: z.string(),
      type: z.string(),
      confirmedAt: z.string().nullable(),
      confirmedVia: z.string().nullable(),
    })
    .nullable(),
  sender: z.string(),
});
const inbox = z.object({
  threads: z.array(
    z.object({
      patientId: z.uuid(),
      patientName: z.string(),
      lastMessage: z.string(),
      lastAt: z.string(),
      lastDirection: z.string(),
      unread: z.number(),
    }),
  ),
  unconfirmed: z.array(
    z.object({
      appointmentId: z.uuid(),
      patientId: z.uuid(),
      patientName: z.string(),
      start: z.string(),
      type: z.string(),
      reminded: z.boolean(),
      phone: z.string().nullable(),
    }),
  ),
  unreadTotal: z.number(),
});

export type Thread = z.infer<typeof thread>;
export type Inbox = z.infer<typeof inbox>;
const nothing = z.unknown();

export const getInbox = (signal: AbortSignal) => getJson('/messages/inbox', inbox, signal);
export const getThread = (patientId: string, signal: AbortSignal) =>
  getJson(`/patients/${patientId}/messages`, thread, signal);
export const sendMessage = (patientId: string, body: string, channel: 'Text' | 'Email') =>
  writeJson(`/patients/${patientId}/messages`, 'POST', { body, channel }, nothing);
export const simulateReply = (patientId: string, body: string) =>
  post(`/patients/${patientId}/messages/simulate-reply`, { body });
export const markRead = (patientId: string) => post(`/patients/${patientId}/messages/read`, {});
export const savePreferences = (patientId: string, textConsent: boolean, emailConsent: boolean) =>
  writeJson(
    `/patients/${patientId}/contact-preferences`,
    'PUT',
    { textConsent, emailConsent },
    preference,
  );
export const sendReminders = () =>
  writeJson('/messages/send-reminders', 'POST', {}, z.object({ sent: z.number() }));
export const confirmVisit = (appointmentId: string, via: string) =>
  post(`/appointments/${appointmentId}/confirm`, { via });
