import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { z } from 'zod';
import { ApiError, getJson, post } from '../../lib/http';
import { practiceDateTime } from '../../lib/practice-time';

const reviews = z.array(
  z.object({
    id: z.uuid(),
    submittedAt: z.string(),
    signatureName: z.string(),
    phone: z.string().nullable(),
    email: z.string().nullable(),
    phoneChanged: z.boolean(),
    emailChanged: z.boolean(),
    textConsent: z.boolean().nullable(),
    history: z.array(z.object({ kind: z.string(), text: z.string(), new: z.boolean() })),
    notes: z.string().nullable(),
  }),
);

async function send(path: string, body: object) {
  const response = await post(path, body);
  if (!response.ok) {
    const problem = (await response.json().catch(() => ({}))) as { title?: string; code?: string };
    throw new ApiError(response.status, problem.code, problem.title ?? 'Unable to save.');
  }
}

/** Intake forms the patient sent from their phone, waiting for staff to accept them into the record. */
export function IntakeReviewPanel({
  patientId,
  treating,
}: {
  patientId: string;
  treating: boolean;
}) {
  const queryClient = useQueryClient();
  const pending = useQuery({
    queryKey: ['intake', patientId],
    queryFn: ({ signal }) => getJson(`/patients/${patientId}/intake`, reviews, signal),
  });
  const [picked, setPicked] = useState<Record<string, number[]>>({});
  const done = () =>
    Promise.all(
      ['intake', 'medical-history', 'patient', 'patient-summary'].map((key) =>
        queryClient.invalidateQueries({ queryKey: [key] }),
      ),
    );
  const apply = useMutation({
    mutationFn: ({
      id,
      items,
      submittedAt,
    }: {
      id: string;
      items: number[];
      submittedAt: string;
    }) => send(`/intake/${id}/apply`, { contact: true, historyItems: items, submittedAt }),
    onSuccess: done,
  });
  const dismiss = useMutation({
    mutationFn: (id: string) => send(`/intake/${id}/dismiss`, {}),
    onSuccess: done,
  });
  if (!pending.data?.length) return null;
  return (
    <section className="surface intake-review" aria-label="Intake to review">
      {pending.data.map((form) => {
        const chosen =
          picked[form.id] ?? form.history.flatMap((item, index) => (item.new ? [index] : []));
        return (
          <div key={form.id}>
            <h2>Intake form to review</h2>
            <p className="muted">
              Signed by {form.signatureName} on {practiceDateTime(form.submittedAt)}
            </p>
            <ul className="intake-items">
              {form.phoneChanged && <li>New mobile number: {form.phone}</li>}
              {form.emailChanged && <li>New email: {form.email}</li>}
              {form.textConsent !== null && (
                <li>{form.textConsent ? 'Agrees to text reminders' : 'Does not want texts'}</li>
              )}
              {form.history.map((item, index) => (
                <li key={index}>
                  <label>
                    <input
                      type="checkbox"
                      disabled={!item.new || !treating}
                      checked={item.new && chosen.includes(index)}
                      onChange={(event) =>
                        setPicked((current) => ({
                          ...current,
                          [form.id]: event.target.checked
                            ? [...chosen, index]
                            : chosen.filter((value) => value !== index),
                        }))
                      }
                    />{' '}
                    {item.kind}: {item.text}
                    {!item.new && <span className="muted"> (already on record)</span>}
                  </label>
                </li>
              ))}
              {form.notes && <li>Note from the patient: {form.notes}</li>}
            </ul>
            {!treating && form.history.some((item) => item.new) && (
              <p className="muted">A dentist or hygienist accepts the health history items.</p>
            )}
            <div className="inline-actions">
              <button
                className="primary-button"
                disabled={apply.isPending}
                onClick={() =>
                  apply.mutate({
                    id: form.id,
                    items: treating ? chosen : [],
                    submittedAt: form.submittedAt,
                  })
                }
              >
                {treating ? 'Accept ticked items' : 'Accept contact details'}
              </button>
              <button
                className="secondary-button"
                disabled={dismiss.isPending}
                onClick={() => dismiss.mutate(form.id)}
              >
                Dismiss
              </button>
            </div>
            {(apply.error ?? dismiss.error) && (
              <p className="error" role="alert">
                {(apply.error ?? dismiss.error)?.message}
              </p>
            )}
          </div>
        );
      })}
    </section>
  );
}
