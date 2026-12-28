import { DateTime } from 'luxon';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router';
import { ApiError } from '../../lib/http';
import {
  loadPatientRecalls,
  loadRecallTypes,
  recallBookingLink,
  recallKeys,
  setPatientRecall,
  type PatientRecall,
} from './recall-api';
import { practiceDate } from '../../lib/practice-time';

/** The patient's recalls on the overview: when each is due, with a booking link and a way to change or pause it. */
export function RecallPanel({ patientId }: { patientId: string }) {
  const recalls = useQuery({
    queryKey: recallKeys.patient(patientId),
    queryFn: ({ signal }) => loadPatientRecalls(patientId, signal),
  });
  const types = useQuery({
    queryKey: recallKeys.types,
    queryFn: ({ signal }) => loadRecallTypes(signal),
  });
  const [editing, setEditing] = useState<string | null>(null);
  const missing = types.data?.filter(
    (type) => type.active && !recalls.data?.some((recall) => recall.recallTypeId === type.id),
  );

  return (
    <section className="surface form-surface" aria-labelledby="recall-heading">
      <h2 id="recall-heading">Recall</h2>
      {recalls.isPending && <p role="status">Loading recall…</p>}
      {recalls.data?.length === 0 && (
        <p className="muted">
          No recall yet. It is set automatically when a cleaning or exam is completed.
        </p>
      )}
      <ul className="family-list">
        {recalls.data?.map((recall) => (
          <li key={recall.id}>
            {editing === recall.recallTypeId ? (
              <RecallEditor
                patientId={patientId}
                typeId={recall.recallTypeId}
                recall={recall}
                close={() => setEditing(null)}
              />
            ) : (
              <>
                <span>
                  <strong>{recall.name}</strong>{' '}
                  <span
                    className={`recall-status ${recall.status.toLowerCase().replace(' ', '-')}`}
                  >
                    {recall.status}
                  </span>
                  <span className="muted">
                    {' '}
                    · due {recall.dueOn}
                    {recall.lastDoneOn ? ` · last ${recall.lastDoneOn}` : ''}
                    {recall.note ? ` · ${recall.note}` : ''}
                  </span>
                </span>
                <span className="inline-actions">
                  {recall.nextVisit ? (
                    <span className="muted">Booked {practiceDate(recall.nextVisit.start)}</span>
                  ) : (
                    !recall.paused && (
                      <Link
                        className="text-button"
                        to={recallBookingLink(patientId, recall.appointmentTypeId, recall.dueOn)}
                      >
                        Book
                      </Link>
                    )
                  )}
                  <button className="text-button" onClick={() => setEditing(recall.recallTypeId)}>
                    Change
                  </button>
                </span>
              </>
            )}
          </li>
        ))}
      </ul>
      {!!missing?.length && editing === null && (
        <label className="inline-field">
          Add recall{' '}
          <select value="" onChange={(event) => setEditing(event.target.value || null)}>
            <option value="">Choose…</option>
            {missing.map((type) => (
              <option key={type.id} value={type.id}>
                {type.name} (every {type.intervalMonths} months)
              </option>
            ))}
          </select>
        </label>
      )}
      {editing !== null && !recalls.data?.some((recall) => recall.recallTypeId === editing) && (
        <RecallEditor patientId={patientId} typeId={editing} close={() => setEditing(null)} />
      )}
    </section>
  );
}

function RecallEditor({
  patientId,
  typeId,
  recall,
  close,
}: {
  patientId: string;
  typeId: string;
  recall?: PatientRecall;
  close: () => void;
}) {
  const queryClient = useQueryClient();
  const [dueOn, setDueOn] = useState(recall?.dueOn ?? DateTime.now().toISODate());
  const [paused, setPaused] = useState(recall?.paused ?? false);
  const [note, setNote] = useState(recall?.note ?? '');
  const save = useMutation({
    mutationFn: () => setPatientRecall(patientId, typeId, { dueOn, paused, note: note || null }),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['recalls'] });
      close();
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
      <div className="form-grid">
        <div className="field">
          <label htmlFor={`recall-due-${typeId}`}>Due on</label>
          <input
            id={`recall-due-${typeId}`}
            type="date"
            required
            value={dueOn}
            onChange={(event) => setDueOn(event.target.value)}
          />
        </div>
        <div className="field">
          <label htmlFor={`recall-note-${typeId}`}>Note</label>
          <input
            id={`recall-note-${typeId}`}
            maxLength={240}
            value={note}
            onChange={(event) => setNote(event.target.value)}
          />
        </div>
        <label className="inline-field">
          <input
            type="checkbox"
            checked={paused}
            onChange={(event) => setPaused(event.target.checked)}
          />{' '}
          Paused
        </label>
      </div>
      {save.isError && (
        <p className="error" role="alert">
          {save.error instanceof ApiError ? save.error.message : 'Unable to save the recall.'}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={save.isPending}>
          Save recall
        </button>
        <button className="secondary-button" type="button" onClick={close}>
          Cancel
        </button>
      </div>
    </form>
  );
}
