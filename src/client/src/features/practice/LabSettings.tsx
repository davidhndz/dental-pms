import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { labKeys, listLabs, saveLab, type OutsideLab } from '../labs/lab-api';

type Draft = {
  id?: string;
  version?: string;
  name: string;
  phone: string;
  turnaroundDays: number;
  active: boolean;
};
const blank: Draft = { name: '', phone: '', turnaroundDays: 10, active: true };

/** The outside labs the practice sends work to, and how many working days each usually takes. */
export function LabSettings() {
  const queryClient = useQueryClient();
  const labs = useQuery({ queryKey: labKeys.labs, queryFn: ({ signal }) => listLabs(signal) });
  const [draft, setDraft] = useState<Draft | null>(null);
  const save = useMutation({
    mutationFn: (value: Draft) => saveLab({ ...value, phone: value.phone.trim() || null }),
    onSuccess: async () => {
      setDraft(null);
      await queryClient.invalidateQueries({ queryKey: labKeys.labs });
    },
  });
  const edit = (lab: OutsideLab) => setDraft({ ...lab, phone: lab.phone ?? '' });

  return (
    <section className="settings-section" aria-label="Outside labs">
      <div className="section-heading">
        <div>
          <h2>Outside labs</h2>
          <small className="muted">
            Turnaround sets when a case is due back, counted in working days from sending.
          </small>
        </div>
        {!draft && (
          <button className="primary-button" onClick={() => setDraft(blank)}>
            Add lab
          </button>
        )}
      </div>
      {draft && (
        <form
          className="sub-form"
          onSubmit={(event) => {
            event.preventDefault();
            save.mutate(draft);
          }}
        >
          <label>
            Name
            <input
              required
              maxLength={120}
              value={draft.name}
              onChange={(event) => setDraft({ ...draft, name: event.target.value })}
            />
          </label>
          <label>
            Phone
            <input
              maxLength={40}
              value={draft.phone}
              onChange={(event) => setDraft({ ...draft, phone: event.target.value })}
            />
          </label>
          <label>
            Turnaround (working days)
            <input
              type="number"
              min={1}
              max={60}
              required
              value={draft.turnaroundDays}
              onChange={(event) =>
                setDraft({ ...draft, turnaroundDays: Number(event.target.value) })
              }
            />
          </label>
          <label className="checkbox-row">
            <input
              type="checkbox"
              checked={draft.active}
              onChange={(event) => setDraft({ ...draft, active: event.target.checked })}
            />
            Active
          </label>
          {save.isError && (
            <p className="error" role="alert">
              {save.error.message}
            </p>
          )}
          <div className="inline-actions">
            <button className="primary-button" disabled={save.isPending}>
              Save lab
            </button>
            <button type="button" className="secondary-button" onClick={() => setDraft(null)}>
              Cancel
            </button>
          </div>
        </form>
      )}
      {labs.isPending && <p role="status">Loading labs…</p>}
      {labs.isError && <p role="alert">Unable to load labs.</p>}
      {labs.data && (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Lab</th>
                <th>Phone</th>
                <th>Turnaround</th>
                <th>Status</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {labs.data.map((lab) => (
                <tr key={lab.id}>
                  <td>{lab.name}</td>
                  <td>{lab.phone ?? '—'}</td>
                  <td>{lab.turnaroundDays} working days</td>
                  <td>{lab.active ? 'Active' : 'Inactive'}</td>
                  <td>
                    <button className="text-button" onClick={() => edit(lab)}>
                      Edit
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
