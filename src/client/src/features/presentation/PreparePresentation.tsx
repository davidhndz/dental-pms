import { toothLabel } from '../imaging/teeth';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Sparkles } from 'lucide-react';
import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { ApiError } from '../../lib/http';
import { listPlans, treatmentKeys } from '../treatments/treatment-api';
import { OptionSummary } from './OptionCard';
import {
  editPresentationText,
  listPresentations,
  preparePresentation,
  presentationKeys,
  presentToPatient,
  type Presentation,
} from './presentation-api';
import { practiceDateTime } from '../../lib/practice-time';

/** The doctor's step: pick the treatments, read the wording and the live options, then hand the screen to the patient. */
export function PreparePresentation({
  patientId,
  scanId,
  onClose,
}: {
  patientId: string;
  scanId: string | null;
  onClose: () => void;
}) {
  const queryClient = useQueryClient();
  const plans = useQuery({
    queryKey: treatmentKeys.plans(patientId),
    queryFn: ({ signal }) => listPlans(patientId, signal),
  });
  const history = useQuery({
    queryKey: presentationKeys.list(patientId),
    queryFn: ({ signal }) => listPresentations(patientId, signal),
  });
  const candidates = (plans.data ?? [])
    .flatMap((plan) => plan.items)
    .filter((item) => item.status === 'Proposed' || item.status === 'Accepted');
  const [picked, setPicked] = useState<string[]>();
  const selected = picked ?? candidates.slice(0, 6).map((item) => item.id);
  const [draft, setDraft] = useState<Presentation>();

  const prepare = useMutation({
    mutationFn: () => preparePresentation(patientId, scanId, selected),
    onSuccess: async (created) => {
      setDraft(created);
      await queryClient.invalidateQueries({ queryKey: presentationKeys.list(patientId) });
    },
  });

  return (
    <section className="prepare-presentation" aria-label="Prepare presentation">
      <div className="section-heading">
        <h2>Prepare presentation</h2>
        <button type="button" className="text-button" onClick={onClose}>
          Close
        </button>
      </div>
      {draft ? (
        <DraftReview
          key={draft.id}
          patientId={patientId}
          presentation={draft}
          onChange={setDraft}
          onRestart={() => setDraft(undefined)}
        />
      ) : (
        <>
          {plans.isPending && <p role="status">Loading treatments…</p>}
          {plans.data && candidates.length === 0 && (
            <p className="muted">
              Nothing to present yet. Pin a finding and propose a treatment for it, or propose one
              in Treatments.
            </p>
          )}
          {candidates.length > 0 && (
            <fieldset className="treatment-picks">
              <legend>Treatments to present (up to 6)</legend>
              {candidates.map((item) => (
                <label key={item.id} className="checkbox">
                  <input
                    type="checkbox"
                    checked={selected.includes(item.id)}
                    disabled={!selected.includes(item.id) && selected.length >= 6}
                    onChange={(event) =>
                      setPicked(
                        event.target.checked
                          ? [...selected, item.id]
                          : selected.filter((id) => id !== item.id),
                      )
                    }
                  />
                  {item.procedureName}
                  {item.toothNumber ? ` · tooth ${toothLabel(item.toothNumber)}` : ''}
                  {item.status === 'Accepted' ? ' · already accepted' : ''}
                </label>
              ))}
            </fieldset>
          )}
          <button
            type="button"
            className="primary-button"
            disabled={selected.length === 0 || prepare.isPending}
            aria-busy={prepare.isPending}
            onClick={() => prepare.mutate()}
          >
            <Sparkles size={16} aria-hidden="true" />
            {prepare.isPending ? 'Building options and wording…' : 'Build presentation'}
          </button>
          {prepare.isError && (
            <p className="error" role="alert">
              {prepare.error instanceof ApiError
                ? prepare.error.message
                : 'Unable to build the presentation.'}
            </p>
          )}
          {history.data && history.data.length > 0 && (
            <>
              <h3>Earlier presentations</h3>
              <ul className="record-list compact-list">
                {history.data.slice(0, 5).map((item) => (
                  <li key={item.id}>
                    <Link to={`/patients/${patientId}/present/${item.id}`}>
                      {item.treatments.join(', ')}
                    </Link>
                    <small className="muted">
                      {item.status} · {practiceDateTime(item.createdAt)}
                    </small>
                  </li>
                ))}
              </ul>
            </>
          )}
        </>
      )}
    </section>
  );
}

function DraftReview({
  patientId,
  presentation,
  onChange,
  onRestart,
}: {
  patientId: string;
  presentation: Presentation;
  onChange: (next: Presentation) => void;
  onRestart: () => void;
}) {
  const navigate = useNavigate();
  const [text, setText] = useState(() =>
    presentation.content.items.map((item) => ({
      treatmentItemId: item.treatmentItemId,
      headline: item.headline,
      explanation: item.explanation,
      whyNow: item.whyNow,
    })),
  );
  const [summary, setSummary] = useState(presentation.content.summary);
  const edited =
    summary !== presentation.content.summary ||
    text.some((entry, index) => {
      const original = presentation.content.items[index];
      return (
        entry.headline !== original.headline ||
        entry.explanation !== original.explanation ||
        entry.whyNow !== original.whyNow
      );
    });

  const present = useMutation({
    mutationFn: async () => {
      const current = edited
        ? await editPresentationText(presentation, text, summary)
        : presentation;
      return presentToPatient(current);
    },
    onSuccess: (next) => {
      onChange(next);
      void navigate(`/patients/${patientId}/present/${next.id}`);
    },
  });
  const run = presentation.agentRun;
  const content = presentation.content;

  return (
    <div className="draft-review">
      <p className="muted">
        Check every sentence before the patient sees it. Prices, coverage and ready times are
        computed by the system; the wording only repeats them.
      </p>
      {content.items.map((item, index) => (
        <article key={item.treatmentItemId} className="draft-item">
          <header>
            <strong>
              {item.procedure}
              {item.toothNumber ? ` · tooth ${toothLabel(item.toothNumber)}` : ''}
            </strong>
            <small className="muted">{item.code}</small>
          </header>
          <label className="field">
            <span>Headline</span>
            <input
              value={text[index].headline}
              maxLength={90}
              onChange={(event) =>
                setText((current) =>
                  current.map((entry, at) =>
                    at === index ? { ...entry, headline: event.target.value } : entry,
                  ),
                )
              }
            />
          </label>
          <label className="field">
            <span>What it is</span>
            <textarea
              rows={3}
              maxLength={700}
              value={text[index].explanation}
              onChange={(event) =>
                setText((current) =>
                  current.map((entry, at) =>
                    at === index ? { ...entry, explanation: event.target.value } : entry,
                  ),
                )
              }
            />
          </label>
          <label className="field">
            <span>Why now (optional)</span>
            <textarea
              rows={2}
              maxLength={400}
              value={text[index].whyNow}
              onChange={(event) =>
                setText((current) =>
                  current.map((entry, at) =>
                    at === index ? { ...entry, whyNow: event.target.value } : entry,
                  ),
                )
              }
            />
          </label>
          <div className="draft-options">
            {item.options.map((option) => (
              <OptionSummary key={option.kind} option={option} />
            ))}
          </div>
        </article>
      ))}
      <label className="field">
        <span>Summary</span>
        <textarea
          rows={2}
          maxLength={600}
          value={summary}
          onChange={(event) => setSummary(event.target.value)}
        />
      </label>
      <details className="agent-trace">
        <summary>
          How this was written: {content.writtenBy}
          {content.fallbackReason ? ` (${content.fallbackReason})` : ''}
        </summary>
        {run ? (
          <>
            <p className="muted">
              {run.model} · {run.outcome} · {(run.durationMs / 1000).toFixed(1)} s ·{' '}
              {run.inputTokens.toLocaleString()} tokens in, {run.outputTokens.toLocaleString()} out
              {run.detail ? ` · ${run.detail}` : ''}
            </p>
            <ol>
              {run.trace.map((step, index) => (
                <li key={index}>
                  <strong>{step.step}</strong> {step.detail}
                </li>
              ))}
            </ol>
          </>
        ) : (
          <p className="muted">
            Standard wording, filled in from the findings and the computed options. No model was
            used and nothing left the practice.
          </p>
        )}
      </details>
      <div className="inline-actions">
        <button
          type="button"
          className="primary-button"
          disabled={present.isPending}
          aria-busy={present.isPending}
          onClick={() => present.mutate()}
        >
          {present.isPending ? 'Opening…' : 'Approve and present to patient'}
        </button>
        <button type="button" className="secondary-button" onClick={onRestart}>
          Start over
        </button>
      </div>
      {present.isError && (
        <p className="error" role="alert">
          {present.error instanceof ApiError
            ? present.error.message
            : 'Unable to open the presentation.'}
        </p>
      )}
    </div>
  );
}
