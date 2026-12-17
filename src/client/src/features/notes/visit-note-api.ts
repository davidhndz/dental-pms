import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';

const soap = z.object({
  subjective: z.string(),
  objective: z.string(),
  assessment: z.string(),
  plan: z.string(),
});
const addendum = z.object({
  id: z.uuid(),
  content: z.string(),
  createdAt: z.string(),
  authorName: z.string(),
});
const note = z.object({
  id: z.uuid(),
  patientId: z.uuid(),
  appointmentId: z.uuid(),
  visitAt: z.string(),
  appointmentType: z.string(),
  authorName: z.string(),
  createdAt: z.string(),
  updatedAt: z.string(),
  version: z.uuid(),
  content: soap,
  signedAt: z.string().nullable(),
  signedBy: z.string().nullable(),
  canEdit: z.boolean(),
  addenda: z.array(addendum),
});
const chart = z.object({ note: note.nullable(), canCreate: z.boolean() });
const history = z.object({ items: z.array(note), hasMore: z.boolean() });

export type Soap = z.infer<typeof soap>;
export type VisitNote = z.infer<typeof note>;
export const noteKeys = {
  history: (patientId: string) => ['visit-notes', patientId],
  visit: (appointmentId: string) => ['visit-note', appointmentId],
};

export function getVisitNote(appointmentId: string, signal: AbortSignal) {
  return getJson(`/appointments/${appointmentId}/clinical-note`, chart, signal);
}

export function listVisitNotes(patientId: string, page: number, signal: AbortSignal) {
  return getJson(`/patients/${patientId}/clinical-notes?page=${page}`, history, signal);
}

export function saveDraft(
  appointmentId: string,
  content: Soap,
  previous?: { id: string; version: string },
) {
  return previous
    ? writeJson(
        `/clinical-notes/${previous.id}`,
        'PUT',
        { content, expectedVersion: previous.version },
        note,
      )
    : writeJson('/clinical-notes', 'POST', { appointmentId, content }, note);
}

export function signVisitNote(id: string, version: string) {
  return writeJson(`/clinical-notes/${id}/sign`, 'POST', { expectedVersion: version }, note);
}

export function appendAddendum(id: string, content: string, requestId: string) {
  return writeJson(`/clinical-notes/${id}/addenda`, 'POST', { content, requestId }, note);
}
