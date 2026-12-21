import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import {
  loadMedicalHistory,
  medicalCategory,
  saveHistory,
  type MedicalHistoryItem,
  type Patient,
} from './patient-api';
import { practiceDateTime } from '../../lib/practice-time';

export function MedicalHistoryPanel({ patient }: { patient: Patient }) {
  const [includeHistory, setIncludeHistory] = useState(false);
  const [page, setPage] = useState(1);
  const [editor, setEditor] = useState<MedicalHistoryItem | 'new' | null>(null);
  const history = useQuery({
    queryKey: ['medical-history', patient.id, includeHistory, page],
    queryFn: ({ signal }) => loadMedicalHistory(patient.id, includeHistory, page, signal),
  });

  if (history.isPending) return <p role="status">Loading medical history…</p>;
  if (history.isError)
    return (
      <div>
        <p className="error" role="alert">
          Unable to load medical history.
        </p>
        <button className="secondary-button" onClick={() => void history.refetch()}>
          Try again
        </button>
      </div>
    );

  return (
    <section className="surface form-surface">
      <div className="section-heading">
        <h2>Medical history</h2>
        {patient.active && !editor && (
          <button className="secondary-button" onClick={() => setEditor('new')}>
            Add history item
          </button>
        )}
      </div>
      {history.data.canViewHistory && (
        <label className="checkbox">
          <input
            type="checkbox"
            checked={includeHistory}
            onChange={(event) => {
              setIncludeHistory(event.target.checked);
              setPage(1);
            }}
          />{' '}
          Show prior revisions
        </label>
      )}
      {editor && (
        <HistoryEditor
          patientId={patient.id}
          entry={editor === 'new' ? undefined : editor}
          clinical={history.data.canManageClinicalAlerts}
          close={() => setEditor(null)}
        />
      )}
      {!history.data.entries.length && <p className="muted">No medical history items available.</p>}
      <ul className="record-list">
        {history.data.entries.map((entry) => (
          <li key={entry.id}>
            <div className="section-heading">
              <strong>
                {entry.type}
                {entry.active ? '' : ' · Inactive'}
              </strong>
              {patient.active && entry.canEdit && !editor && (
                <button className="secondary-button" onClick={() => setEditor(entry)}>
                  Amend
                </button>
              )}
            </div>
            <p className="record-text">{entry.text}</p>
            <p className="record-reference">
              {entry.authorName} · {practiceDateTime(entry.recordedAt)}
              {entry.reviewed ? ' · Clinically reviewed' : ''}
              {entry.supersedesId ? ' · Revision' : ''}
            </p>
          </li>
        ))}
      </ul>
      {(page > 1 || history.data.hasMore) && (
        <div className="pagination">
          <button
            className="secondary-button"
            onClick={() => setPage(page - 1)}
            disabled={page === 1}
          >
            Previous
          </button>
          <button
            className="secondary-button"
            onClick={() => setPage(page + 1)}
            disabled={!history.data.hasMore}
          >
            Next
          </button>
        </div>
      )}
    </section>
  );
}

function HistoryEditor({
  patientId,
  entry,
  clinical,
  close,
}: {
  patientId: string;
  entry?: MedicalHistoryItem;
  clinical: boolean;
  close: () => void;
}) {
  const queryClient = useQueryClient();
  const mutation = useMutation({
    mutationFn: (values: Parameters<typeof saveHistory>[1]) =>
      saveHistory(patientId, values, entry?.id),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['medical-history', patientId] });
      close();
    },
  });

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    const type = entry?.type ?? medicalCategory.parse(data.get('category'));
    mutation.mutate({
      type,
      text: String(data.get('description') ?? ''),
      active: !entry || data.has('active'),
      reviewed: data.has('reviewed'),
    });
  }

  return (
    <form className="sub-form" onSubmit={submit}>
      {!entry && (
        <div className="field">
          <label htmlFor="history-category">Category</label>
          <select id="history-category" name="category">
            {medicalCategory.options
              .filter((type) => clinical || type !== 'Alert')
              .map((type) => (
                <option key={type}>{type}</option>
              ))}
          </select>
        </div>
      )}
      <div className="field">
        <label htmlFor="history-description">
          {entry ? `${entry.type} correction` : 'Description'}
        </label>
        <textarea
          id="history-description"
          name="description"
          required
          maxLength={1000}
          defaultValue={entry?.text}
          rows={3}
        />
      </div>
      {entry && (
        <label className="checkbox">
          <input type="checkbox" name="active" defaultChecked={entry.active} /> Active item
        </label>
      )}
      {clinical && entry?.type !== 'Alert' && (
        <label className="checkbox">
          <input type="checkbox" name="reviewed" defaultChecked={entry?.reviewed} /> Confirm
          clinical review
        </label>
      )}
      {mutation.isError && (
        <p className="error" role="alert">
          {mutation.error instanceof ApiError
            ? mutation.error.message
            : 'Unable to save medical history.'}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={mutation.isPending}>
          {mutation.isPending ? 'Saving…' : 'Save history item'}
        </button>
        <button className="secondary-button" type="button" onClick={close}>
          Cancel
        </button>
      </div>
    </form>
  );
}
