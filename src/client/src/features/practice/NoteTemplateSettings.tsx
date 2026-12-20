import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { ApiError } from '../../lib/http';
import { getScheduleOptions } from '../scheduling/schedule-api';
import {
  listNoteTemplates,
  saveNoteTemplate,
  templateKeys,
  type NoteTemplate,
  type Soap,
} from '../notes/visit-note-api';

const sections: [keyof Soap, string][] = [
  ['subjective', 'Subjective'],
  ['objective', 'Objective'],
  ['assessment', 'Assessment'],
  ['plan', 'Plan'],
];

/** Starting text for visit notes. "Fill from visit" puts a template first, then what the visit recorded. */
export function NoteTemplateSettings() {
  const templates = useQuery({
    queryKey: templateKeys.all,
    queryFn: ({ signal }) => listNoteTemplates(signal),
  });
  const [editing, setEditing] = useState<NoteTemplate | 'new' | null>(null);

  return (
    <section className="settings-section" aria-label="Note templates">
      <div className="section-heading">
        <div>
          <h2>Note templates</h2>
          <small className="muted">
            Used by Fill from visit on a visit note. A template tied to an appointment type is
            picked automatically.
          </small>
        </div>
        {!editing && (
          <button className="primary-button" onClick={() => setEditing('new')}>
            New template
          </button>
        )}
      </div>
      {editing && (
        <TemplateForm
          key={editing === 'new' ? 'new' : editing.id}
          template={editing === 'new' ? undefined : editing}
          onDone={() => setEditing(null)}
        />
      )}
      {templates.isPending ? (
        <p role="status">Loading templates…</p>
      ) : templates.isError ? (
        <p className="error" role="alert">
          Unable to load note templates.
        </p>
      ) : (
        <table className="data-table compact">
          <thead>
            <tr>
              <th>Name</th>
              <th>Appointment type</th>
              <th>Status</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {templates.data.map((item) => (
              <tr key={item.id}>
                <td>{item.name}</td>
                <td>{item.appointmentType ?? 'Any'}</td>
                <td>{item.active ? 'Active' : 'Inactive'}</td>
                <td>
                  <button
                    className="text-button"
                    onClick={() => setEditing(item)}
                    disabled={!!editing}
                  >
                    Edit
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

function TemplateForm({ template, onDone }: { template?: NoteTemplate; onDone: () => void }) {
  const queryClient = useQueryClient();
  const options = useQuery({
    queryKey: ['schedule-options'],
    queryFn: ({ signal }) => getScheduleOptions(signal),
  });
  const [name, setName] = useState(template?.name ?? '');
  const [type, setType] = useState(template?.appointmentTypeId ?? '');
  const [active, setActive] = useState(template?.active ?? true);
  const [content, setContent] = useState<Soap>(
    template?.content ?? { subjective: '', objective: '', assessment: '', plan: '' },
  );
  const save = useMutation({
    mutationFn: () =>
      saveNoteTemplate({ name, appointmentTypeId: type || null, content, active }, template),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: templateKeys.all });
      onDone();
    },
  });

  return (
    <form
      className="sub-form"
      onSubmit={(event) => {
        event.preventDefault();
        save.mutate();
      }}
    >
      <div className="inline-form">
        <label>
          Name
          <input
            value={name}
            required
            maxLength={80}
            onChange={(event) => setName(event.target.value)}
          />
        </label>
        <label>
          Appointment type
          <select value={type} onChange={(event) => setType(event.target.value)}>
            <option value="">Any</option>
            {options.data?.appointmentTypes.map((item) => (
              <option key={item.id} value={item.id}>
                {item.name}
              </option>
            ))}
          </select>
        </label>
        <label className="checkbox-row">
          <input
            type="checkbox"
            checked={active}
            onChange={(event) => setActive(event.target.checked)}
          />
          Active
        </label>
      </div>
      {sections.map(([key, label]) => (
        <div className="field" key={key}>
          <label htmlFor={`template-${key}`}>{label}</label>
          <textarea
            id={`template-${key}`}
            rows={2}
            maxLength={2000}
            value={content[key]}
            onChange={(event) => setContent({ ...content, [key]: event.target.value })}
          />
        </div>
      ))}
      {save.isError && (
        <p className="error" role="alert">
          {save.error instanceof ApiError ? save.error.message : 'Unable to save the template.'}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={save.isPending || !name.trim()}>
          Save template
        </button>
        <button type="button" className="secondary-button" onClick={onDone}>
          Cancel
        </button>
      </div>
    </form>
  );
}
