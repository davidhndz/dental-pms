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

const template = z.object({
  id: z.uuid(),
  name: z.string(),
  appointmentTypeId: z.uuid().nullable(),
  appointmentType: z.string().nullable(),
  content: soap,
  active: z.boolean(),
  version: z.uuid(),
});
const draft = z.object({
  content: soap,
  templateId: z.uuid().nullable(),
  templateName: z.string().nullable(),
  sources: z.array(z.string()),
});

export type NoteTemplate = z.infer<typeof template>;
export type NoteDraft = z.infer<typeof draft>;
export const templateKeys = { all: ['note-templates'] as const };

export function listNoteTemplates(signal: AbortSignal) {
  return getJson('/note-templates', z.array(template), signal);
}

export function saveNoteTemplate(
  values: { name: string; appointmentTypeId: string | null; content: Soap; active: boolean },
  previous?: NoteTemplate,
) {
  return previous
    ? writeJson(
        `/note-templates/${previous.id}`,
        'PUT',
        { ...values, expectedVersion: previous.version },
        template,
      )
    : writeJson('/note-templates', 'POST', { ...values, expectedVersion: null }, template);
}

/** templateId: a template's id, 'auto' for the appointment type's template, or 'none'. */
export function getNoteDraft(appointmentId: string, templateId: string) {
  const query =
    templateId === 'none'
      ? '?noTemplate=true'
      : templateId === 'auto'
        ? ''
        : `?templateId=${templateId}`;
  return getJson(`/appointments/${appointmentId}/clinical-note/draft${query}`, draft);
}

/**
 * Puts the draft into the note without losing anything typed: an empty section takes the draft, a section that
 * already holds the draft's text is left alone, and any other section keeps its text with the draft added below.
 */
export function mergeDraft(current: Soap, draftContent: Soap): Soap {
  const merge = (mine: string, theirs: string) => {
    if (!theirs.trim()) return mine;
    if (!mine.trim()) return theirs;
    if (mine.includes(theirs)) return mine;
    return `${mine.trimEnd()}\n${theirs}`.slice(0, 4000);
  };
  return {
    subjective: merge(current.subjective, draftContent.subjective),
    objective: merge(current.objective, draftContent.objective),
    assessment: merge(current.assessment, draftContent.assessment),
    plan: merge(current.plan, draftContent.plan),
  };
}
