import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Sparkles } from 'lucide-react';
import { DateTime } from 'luxon';
import { useState } from 'react';
import { Link } from 'react-router';
import {
  agentKeys,
  applyProposal,
  defaultOption,
  dismissProposal,
  getOpenProposals,
  previewReply,
  writerLabel,
  type Proposal,
  type ProposalKind,
} from './agent-api';

/**
 * Open suggestions from the agents, newest first. Each can be applied with one click or dismissed. After a decision the
 * outcome stays visible here until the next one, so staff can see what was done.
 */
export function ProposalList({
  kind,
  patientId,
  showPatient = false,
  emptyText,
}: {
  kind?: ProposalKind;
  patientId?: string;
  showPatient?: boolean;
  emptyText?: string;
}) {
  const queryClient = useQueryClient();
  const proposals = useQuery({
    queryKey: agentKeys.list(kind, patientId),
    queryFn: ({ signal }) => getOpenProposals(kind, patientId, signal),
    refetchInterval: 10_000,
  });
  const [last, setLast] = useState<Proposal | null>(null);
  const done = (result: Proposal) => {
    setLast(result);
    void queryClient.invalidateQueries({ queryKey: agentKeys.all });
    // Applying can move visits, queue prints and send texts.
    void queryClient.invalidateQueries();
  };

  const open = proposals.data ?? [];
  if (open.length === 0 && !last && !emptyText) return null;
  return (
    <section className="proposal-list" aria-label="Suggested changes">
      {last && (
        <p
          className={last.status === 'Applied' ? 'proposal-result good' : 'proposal-result'}
          role="status"
        >
          <strong>{last.status === 'Applied' ? 'Applied.' : `${last.status}.`}</strong>{' '}
          {last.outcome}
        </p>
      )}
      {open.length === 0 && emptyText && <p className="muted">{emptyText}</p>}
      {open.map((proposal) => (
        <ProposalCard
          key={proposal.id}
          proposal={proposal}
          showPatient={showPatient}
          onDone={done}
        />
      ))}
    </section>
  );
}

export function ProposalCard({
  proposal,
  showPatient,
  onDone,
}: {
  proposal: Proposal;
  showPatient: boolean;
  onDone: (result: Proposal) => void;
}) {
  const [choice, setChoice] = useState(() => defaultOption(proposal)?.key ?? '');
  const option = proposal.options.find((item) => item.key === choice);
  const original = option?.reply ? previewReply(option.reply, proposal.patientName) : null;
  const [edits, setEdits] = useState<Record<string, string>>({});
  const reply = original === null ? null : (edits[choice] ?? original);
  const apply = useMutation({
    mutationFn: () =>
      applyProposal(proposal, choice, reply !== null && reply !== original ? reply : null),
    onSuccess: onDone,
  });
  const dismiss = useMutation({ mutationFn: () => dismissProposal(proposal), onSuccess: onDone });
  const busy = apply.isPending || dismiss.isPending;
  const error = apply.error ?? dismiss.error;
  const expires = DateTime.fromISO(proposal.expiresAt);

  return (
    <article className="surface proposal-card" aria-label={proposal.title}>
      <div className="proposal-head">
        <span className="proposal-tag">
          <Sparkles size={14} aria-hidden="true" /> {writerLabel(proposal.writtenBy)}
        </span>
        <span className="muted">
          {DateTime.fromISO(proposal.createdAt).toRelative()}
          {showPatient && (
            <>
              {' · '}
              <Link to={`/patients/${proposal.patientId}`}>{proposal.patientName}</Link>
            </>
          )}
        </span>
      </div>
      <h3>{proposal.title}</h3>
      {proposal.quote && <blockquote className="proposal-quote">“{proposal.quote}”</blockquote>}
      <p className="proposal-reason">{proposal.reason}</p>
      <fieldset className="proposal-options" disabled={busy}>
        <legend className="visually-hidden">Choose what to do</legend>
        {proposal.options.map((item) => (
          <label
            key={item.key}
            className={item.key === choice ? 'proposal-option chosen' : 'proposal-option'}
          >
            <input
              type="radio"
              name={`proposal-${proposal.id}`}
              value={item.key}
              checked={item.key === choice}
              onChange={() => setChoice(item.key)}
            />
            <span>
              <strong>{item.label}</strong>
              {item.recommended && <span className="proposal-chip">Suggested</span>}
              {item.detail && <span className="muted"> {item.detail}</span>}
              <span className="proposal-steps">
                {item.steps
                  .filter((step) => !(step.kind === 'move' && item.when))
                  .map((step) => step.summary)
                  .join(' · ')}
                {item.reply ? ' · Text the patient' : ''}
              </span>
            </span>
          </label>
        ))}
      </fieldset>
      {reply !== null && (
        <label className="proposal-reply">
          Text to the patient
          <textarea
            rows={3}
            value={reply}
            disabled={busy}
            onChange={(event) =>
              setEdits((current) => ({ ...current, [choice]: event.target.value }))
            }
          />
        </label>
      )}
      {error && (
        <p className="form-error" role="alert">
          {error.message}
        </p>
      )}
      <div className="proposal-actions">
        <button
          type="button"
          className="primary-button"
          disabled={busy || !option}
          onClick={() => apply.mutate()}
        >
          {apply.isPending ? 'Applying…' : 'Apply'}
        </button>
        <button
          type="button"
          className="secondary-button"
          disabled={busy}
          onClick={() => dismiss.mutate()}
        >
          Dismiss
        </button>
        <span className="muted">Expires {expires.toFormat('h:mm a')}</span>
      </div>
    </article>
  );
}
