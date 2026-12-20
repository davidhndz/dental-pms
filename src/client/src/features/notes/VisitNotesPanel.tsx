import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import { useRequestIds } from '../../lib/use-request-ids';
import { usePatientAppointments } from '../scheduling/PatientAppointments';
import { displayAppointmentDate } from '../scheduling/schedule-time';
import {
  appendAddendum,
  getNoteDraft,
  getVisitNote,
  listNoteTemplates,
  listVisitNotes,
  mergeDraft,
  noteKeys,
  templateKeys,
  saveDraft,
  signVisitNote,
  type Soap,
  type VisitNote,
} from './visit-note-api';

const fields = [
  ['subjective', 'Subjective'],
  ['objective', 'Objective'],
  ['assessment', 'Assessment'],
  ['plan', 'Plan'],
] as const;
const empty: Soap = { subjective: '', objective: '', assessment: '', plan: '' };

export function VisitNotesPanel({
  patientId,
  appointmentId,
  timezone,
}: {
  patientId: string;
  appointmentId?: string;
  timezone: string;
}) {
  const [selected, setSelected] = useState(appointmentId);
  const [page, setPage] = useState(1);
  const notes = useQuery({
    queryKey: [...noteKeys.history(patientId), page],
    queryFn: ({ signal }) => listVisitNotes(patientId, page, signal),
  });
  const visits = usePatientAppointments(patientId);
  const eligible =
    visits.data?.recent.filter(
      (item) =>
        item.status === 'InTreatment' ||
        item.status === 'Completed' ||
        item.status === 'CheckedOut',
    ) ?? [];

  return (
    <section className="surface form-surface">
      <h2>Visit notes</h2>
      <div className="field visit-note-picker">
        <label htmlFor="note-visit">Encounter</label>
        <select
          id="note-visit"
          value={selected ?? ''}
          onChange={(event) => setSelected(event.target.value || undefined)}
        >
          <option value="">Select a visit</option>
          {selected && !eligible.some((visit) => visit.id === selected) && (
            <option value={selected}>Selected visit</option>
          )}
          {eligible.map((item) => (
            <option key={item.id} value={item.id}>
              {displayAppointmentDate(item.scheduledStart, timezone)} · {item.appointmentTypeName}
            </option>
          ))}
        </select>
        {visits.isError && (
          <p className="error" role="alert">
            Unable to load encounters.
          </p>
        )}
        {visits.isSuccess && !eligible.length && !selected && (
          <p className="muted">Notes become available once treatment starts.</p>
        )}
      </div>
      {selected && (
        <EncounterNote
          key={selected}
          patientId={patientId}
          appointmentId={selected}
          timezone={timezone}
        />
      )}
      <h3>Note history</h3>
      {notes.isPending && <p role="status">Loading note history…</p>}
      {notes.isError && (
        <p className="error" role="alert">
          Unable to load note history.{' '}
          <button className="text-button" onClick={() => void notes.refetch()}>
            Try again
          </button>
        </p>
      )}
      {notes.data &&
        (notes.data.items.length ? (
          <ul className="record-list">
            {notes.data.items.map((note) => (
              <li key={note.id}>
                <button className="text-button" onClick={() => setSelected(note.appointmentId)}>
                  {displayAppointmentDate(note.visitAt, timezone)} · {note.appointmentType}
                </button>
                <span className="record-reference">
                  {note.signedAt ? 'Signed' : 'Draft'} · {note.authorName}
                </span>
              </li>
            ))}
          </ul>
        ) : (
          <p className="muted">No visit notes recorded.</p>
        ))}
      {(page > 1 || notes.data?.hasMore) && (
        <div className="pagination">
          <button
            className="secondary-button"
            disabled={page === 1}
            onClick={() => setPage(page - 1)}
          >
            Previous
          </button>
          <button
            className="secondary-button"
            disabled={!notes.data?.hasMore}
            onClick={() => setPage(page + 1)}
          >
            Next
          </button>
        </div>
      )}
    </section>
  );
}

function EncounterNote({
  patientId,
  appointmentId,
  timezone,
}: {
  patientId: string;
  appointmentId: string;
  timezone: string;
}) {
  const [message, setMessage] = useState('');
  const client = useQueryClient();
  const encounter = useQuery({
    queryKey: noteKeys.visit(appointmentId),
    queryFn: ({ signal }) => getVisitNote(appointmentId, signal),
  });

  async function update(note: VisitNote, feedback: string) {
    client.setQueryData(noteKeys.visit(appointmentId), { note, canCreate: false });
    await client.invalidateQueries({ queryKey: noteKeys.history(patientId) });
    setMessage(feedback);
  }

  if (encounter.isPending) return <p role="status">Loading encounter note…</p>;
  if (encounter.isError)
    return (
      <p className="error" role="alert">
        Unable to load the encounter note.{' '}
        <button className="text-button" onClick={() => void encounter.refetch()}>
          Try again
        </button>
      </p>
    );

  const note = encounter.data.note;
  return (
    <div className="visit-note-entry">
      {message && (
        <p className="settings-feedback" role="status">
          {message}
        </p>
      )}
      {note?.signedAt ? (
        <SignedNote note={note} timezone={timezone} update={update} />
      ) : encounter.data.canCreate || note?.canEdit ? (
        <DraftNote
          key={note?.id ?? 'draft'}
          appointmentId={appointmentId}
          note={note ?? undefined}
          update={update}
          reload={async () => (await encounter.refetch()).data?.note ?? undefined}
        />
      ) : (
        <p className="muted">No note is available for this encounter.</p>
      )}
    </div>
  );
}

function DraftNote({
  appointmentId,
  note,
  update,
  reload,
}: {
  appointmentId: string;
  note?: VisitNote;
  update: (note: VisitNote, message: string) => Promise<void>;
  reload: () => Promise<VisitNote | undefined>;
}) {
  const [content, setContent] = useState(note?.content ?? empty);
  const [saved, setSaved] = useState(note);
  const [confirm, setConfirm] = useState(false);
  const dirty = fields.some(([key]) => content[key] !== (saved?.content[key] ?? ''));
  const externalChange = !!note && !!saved && note.version !== saved.version;
  const save = useMutation({
    mutationFn: () => saveDraft(appointmentId, content, saved),
    onSuccess: async (next) => {
      setSaved(next);
      setContent(next.content);
      await update(next, 'Draft saved.');
    },
  });
  const sign = useMutation({
    mutationFn: (reviewed: VisitNote) => signVisitNote(reviewed.id, reviewed.version),
    onSuccess: (next) => update(next, 'Note signed.'),
  });
  const pending = save.isPending || sign.isPending;
  const canSign =
    !!saved && !dirty && !externalChange && fields.some(([key]) => content[key].trim());

  async function loadSaved() {
    const latest = await reload();
    if (!latest) return;
    setSaved(latest);
    setContent(latest.content);
    setConfirm(false);
    save.reset();
    sign.reset();
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setConfirm(false);
    save.mutate();
  }

  return (
    <form className="sub-form" onSubmit={submit}>
      <h3>{saved ? 'SOAP draft' : 'New SOAP note'}</h3>
      <FillFromVisit
        appointmentId={appointmentId}
        disabled={pending}
        onFill={(draft) => {
          setContent((current) => mergeDraft(current, draft));
          setConfirm(false);
        }}
      />
      {fields.map(([key, label]) => (
        <div className="field" key={key}>
          <label htmlFor={`note-${key}`}>{label}</label>
          <textarea
            id={`note-${key}`}
            rows={3}
            maxLength={4000}
            value={content[key]}
            disabled={pending}
            onChange={(event) => {
              setContent({ ...content, [key]: event.target.value });
              setConfirm(false);
            }}
          />
        </div>
      ))}
      {(save.isError || sign.isError) && (
        <p className="error" role="alert">
          {failure(save.error ?? sign.error, 'Unable to save the visit note.')}
        </p>
      )}
      {externalChange && (
        <p className="error" role="alert">
          A newer saved version is available.
        </p>
      )}
      {dirty && <p className="muted">Save changes before signing.</p>}
      <div className="inline-actions">
        <button
          className="primary-button"
          disabled={pending || externalChange || (!!saved && !dirty)}
        >
          Save draft
        </button>
        {!confirm && (
          <button
            className="secondary-button"
            type="button"
            disabled={!canSign || pending}
            onClick={() => setConfirm(true)}
          >
            Sign note
          </button>
        )}
        {(externalChange || save.isError || sign.isError) && saved && (
          <button className="text-button" type="button" onClick={() => void loadSaved()}>
            Reload saved version
          </button>
        )}
      </div>
      {confirm && saved && (
        <div className="alert-banner">
          <div>
            <p>Sign this saved version? Later corrections will be recorded as addenda.</p>
            <div className="inline-actions">
              <button
                className="primary-button"
                type="button"
                disabled={pending || !canSign}
                onClick={() => sign.mutate(saved)}
              >
                Confirm signature
              </button>
              <button
                className="secondary-button"
                type="button"
                disabled={pending}
                onClick={() => setConfirm(false)}
              >
                Cancel
              </button>
            </div>
          </div>
        </div>
      )}
    </form>
  );
}

/**
 * Pre-fills the note from what the visit recorded (alerts, findings, perio, X-rays, procedures, appliances, next
 * visit), starting with the chosen template. Nothing is saved until the provider saves the draft.
 */
function FillFromVisit({
  appointmentId,
  disabled,
  onFill,
}: {
  appointmentId: string;
  disabled: boolean;
  onFill: (content: Soap) => void;
}) {
  const [template, setTemplate] = useState('auto');
  const templates = useQuery({
    queryKey: templateKeys.all,
    queryFn: ({ signal }) => listNoteTemplates(signal),
  });
  const fill = useMutation({
    mutationFn: () => getNoteDraft(appointmentId, template),
    onSuccess: (draft) => onFill(draft.content),
  });
  const used = fill.data;
  return (
    <div className="note-fill">
      <label>
        Template
        <select
          value={template}
          onChange={(event) => setTemplate(event.target.value)}
          disabled={disabled}
        >
          <option value="auto">For this appointment type</option>
          <option value="none">No template</option>
          {templates.data
            ?.filter((item) => item.active)
            .map((item) => (
              <option key={item.id} value={item.id}>
                {item.name}
              </option>
            ))}
        </select>
      </label>
      <button
        type="button"
        className="secondary-button"
        disabled={disabled || fill.isPending}
        onClick={() => fill.mutate()}
      >
        {fill.isPending ? 'Filling…' : 'Fill from visit'}
      </button>
      {used && (
        <small className="muted" role="status">
          Added {used.templateName ? `the ${used.templateName} template and ` : ''}
          {used.sources.join(', ').toLowerCase() || 'the visit details'}. Review before saving.
        </small>
      )}
      {fill.isError && (
        <p className="error" role="alert">
          {failure(fill.error, 'Unable to fill the note from the visit.')}
        </p>
      )}
    </div>
  );
}

function SignedNote({
  note,
  timezone,
  update,
}: {
  note: VisitNote;
  timezone: string;
  update: (note: VisitNote, message: string) => Promise<void>;
}) {
  const [editing, setEditing] = useState(false);
  const [content, setContent] = useState('');
  const ids = useRequestIds();
  const [submission, setSubmission] = useState(0);
  const append = useMutation({
    mutationFn: (text: string) =>
      appendAddendum(note.id, text, ids.idFor({ noteId: note.id, text, submission })),
    onSuccess: async (next) => {
      setEditing(false);
      setContent('');
      setSubmission((current) => current + 1);
      await update(next, 'Addendum saved.');
    },
  });

  return (
    <section aria-label="Signed note">
      <h3>Signed SOAP note</h3>
      <p className="muted">
        Signed by {note.signedBy ?? note.authorName}
        {note.signedAt ? ` · ${displayAppointmentDate(note.signedAt, timezone)}` : ''}
      </p>
      <dl className="detail-grid">
        {fields.map(([key, label]) => (
          <div key={key}>
            <dt>{label}</dt>
            <dd className="record-text">{note.content[key] || '—'}</dd>
          </div>
        ))}
      </dl>
      <div className="section-heading">
        <h3>Addenda</h3>
        {!editing && (
          <button className="secondary-button" onClick={() => setEditing(true)}>
            Add addendum
          </button>
        )}
      </div>
      {!note.addenda.length && <p className="muted">No addenda.</p>}
      <ul className="record-list">
        {note.addenda.map((item) => (
          <li key={item.id}>
            <p className="record-text">{item.content}</p>
            <span className="record-reference">
              {item.authorName} · {displayAppointmentDate(item.createdAt, timezone)}
            </span>
          </li>
        ))}
      </ul>
      {editing && (
        <form
          className="sub-form"
          onSubmit={(event) => {
            event.preventDefault();
            if (content.trim()) append.mutate(content.trim());
          }}
        >
          <div className="field">
            <label htmlFor="note-addendum">Addendum</label>
            <textarea
              id="note-addendum"
              rows={3}
              required
              maxLength={4000}
              value={content}
              onChange={(event) => setContent(event.target.value)}
            />
          </div>
          {append.isError && (
            <p className="error" role="alert">
              {failure(append.error, 'Unable to save the addendum.')}
            </p>
          )}
          <div className="inline-actions">
            <button className="primary-button" disabled={append.isPending || !content.trim()}>
              Save addendum
            </button>
            <button
              className="secondary-button"
              type="button"
              disabled={append.isPending}
              onClick={() => setEditing(false)}
            >
              Cancel
            </button>
          </div>
        </form>
      )}
    </section>
  );
}

function failure(error: unknown, fallback: string) {
  return error instanceof ApiError ? error.message : fallback;
}
