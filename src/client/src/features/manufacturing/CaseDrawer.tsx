import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { useState } from 'react';
import {
  decideRevision,
  designKeys,
  getDesignCase,
  orderDesign,
  revisionStatusText,
  type DesignServiceId,
} from '../designs/design-api';
import { toothLabel } from '../imaging/teeth';
import { Link } from 'react-router';
import { ApplianceOrderPanel } from '../orders/ApplianceOrderPanel';
import type { TreatmentItem } from '../treatments/treatment-api';
import {
  type BoardCase,
  type JobRow,
  type ProductionSetup,
  type Requirement,
} from './production-api';
import { RequirementPanel } from './ProductionPage';
import { inProgress, stageText, whenLabel } from './production-labels';
import type { Submit } from './production-form';
import { nextStep, type StepKind } from './production-summary';

const stepLabel: Record<string, string> = {
  Setup: 'Set up printer',
  PostProcess: 'Wash and cure',
};

export function CaseDrawer({
  item,
  zone,
  actor,
  admin,
  setup,
  jobs,
  requirements,
  run,
  close,
  ordering,
  step,
}: {
  item: BoardCase;
  zone: string;
  actor: string;
  admin: boolean;
  setup: ProductionSetup;
  jobs: JobRow[];
  requirements: {
    requirement: Requirement;
    procedureName: string;
    toothNumber: number | null;
    patientId: string;
    patientName: string;
  }[];
  run: Submit;
  close: () => void;
  ordering: boolean;
  /** Runs the case's next step: the same actions as the Needs you strip and the ready-by list. */
  step: (kind: StepKind, item: BoardCase) => void;
}) {
  const entry = requirements.find((row) => row.requirement.id === item.requirementId);
  return (
    <aside className="schedule-drawer case-drawer" aria-label="Appliance details">
      <div className="section-heading">
        <h2>{item.appliance}</h2>
        <button className="text-button" type="button" onClick={close}>
          Close
        </button>
      </div>
      <p className="case-patient">
        <Link to={`/patients/${item.patientId}`}>{item.patientName}</Link>
        {item.toothNumber ? ` · tooth ${toothLabel(item.toothNumber)}` : ''}
      </p>
      <p className="case-stage">
        <span className={`stage-chip stage-${item.stage}`}>{stageText(item)}</span>
        {inProgress(item.stage) && <span className="muted"> {item.progress}% done</span>}
      </p>
      <NextStep item={item} zone={zone} step={step} />
      {item.design && item.design !== 'None' && item.requirementId && (
        <DesignPanel item={item} run={run} />
      )}
      {item.lastMove && (
        <p className="muted">
          {item.lastMove.reason}: now {whenLabel(item.lastMove.toStart, zone)}, was{' '}
          {whenLabel(item.lastMove.fromStart, zone)}.
        </p>
      )}
      {item.resinUsedMl ? <p className="muted">Resin used so far: {item.resinUsedMl} mL</p> : null}
      {(item.attention ?? item.risk) && <p className="case-alert">{item.attention ?? item.risk}</p>}
      {item.stage === 'NeedsOrder' && ordering && (
        <ApplianceOrderPanel
          patientId={item.patientId}
          item={
            {
              id: item.id,
              procedureName: item.appliance,
              status: item.treatmentStatus,
            } as unknown as TreatmentItem
          }
          close={close}
        />
      )}
      <dl className="case-facts-list case-facts-card">
        {item.printer && (
          <>
            <dt>Printer</dt>
            <dd>{item.printer}</dd>
          </>
        )}
        {item.plannedStart && (
          <>
            <dt>Starts</dt>
            <dd>{whenLabel(item.plannedStart, zone)}</dd>
          </>
        )}
        {item.readyAt && (
          <>
            <dt>Ready</dt>
            <dd>{whenLabel(item.readyAt, zone)}</dd>
          </>
        )}
        {item.neededBy && (
          <>
            <dt>Needed by</dt>
            <dd>{whenLabel(item.neededBy, zone)}</dd>
          </>
        )}
        {item.fittingStart && (
          <>
            <dt>Fitting visit</dt>
            <dd>
              <Link to={`/patients/${item.patientId}`}>{whenLabel(item.fittingStart, zone)}</Link>
            </dd>
          </>
        )}
        {item.scanName && (
          <>
            <dt>Scan</dt>
            <dd>{item.scanName}</dd>
          </>
        )}
      </dl>
      {item.steps.length > 0 && (
        <>
          <h3 className="case-subhead">Steps</h3>
          <ol className="case-steps">
            {item.steps.map((step) => (
              <li key={step.type} className={step.status === 'Completed' ? 'done' : undefined}>
                <span className="case-step-mark" aria-hidden="true">
                  {step.status === 'Completed' ? '✓' : step.status === 'InProgress' ? '•' : ''}
                </span>
                <span>
                  <strong>{stepLabel[step.type] ?? step.type}</strong> · {step.staffName}
                  <span className="case-step-when">
                    {whenLabel(step.start, zone)}
                    {step.status === 'Completed'
                      ? ' · done'
                      : step.status === 'InProgress'
                        ? ' · in progress'
                        : ''}
                  </span>
                </span>
              </li>
            ))}
          </ol>
        </>
      )}
      {entry && (
        <details className="case-advanced">
          <summary>Advanced</summary>
          <p className="muted">Workflow tag: {item.tag}</p>
          <RequirementPanel
            entry={entry}
            jobs={jobs}
            setup={setup}
            actor={actor}
            admin={admin}
            focused={false}
            run={run}
          />
        </details>
      )}
    </aside>
  );
}

/**
 * Design orders: which service designs it, every revision with what changed, and the approval for the revision the
 * dentist actually looked at. All three services are simulated; nothing is really designed.
 */
function DesignPanel({ item, run }: { item: BoardCase; run: Submit }) {
  const queryClient = useQueryClient();
  const requirementId = item.requirementId!;
  const design = useQuery({
    queryKey: designKeys.case(requirementId),
    queryFn: ({ signal }) => getDesignCase(requirementId, signal),
  });
  const [ordering, setOrdering] = useState(false);
  const [service, setService] = useState<DesignServiceId>('AiStudio');
  const [instructions, setInstructions] = useState('');
  const [changes, setChanges] = useState('');
  const [sendingBack, setSendingBack] = useState(false);
  const act = (action: () => Promise<unknown>) =>
    run(async () => {
      await action();
      setOrdering(false);
      setSendingBack(false);
      setChanges('');
      setInstructions('');
      await queryClient.invalidateQueries({ queryKey: designKeys.case(requirementId) });
    });

  if (design.isPending) return <p className="muted">Loading the design…</p>;
  if (design.isError)
    return (
      <p className="error" role="alert">
        Unable to load the design.
      </p>
    );
  const current = design.data;
  const latest = current.revisions[0];
  const label =
    current.design === 'Designing'
      ? `${latest?.serviceName ?? 'The design service'} is preparing revision ${latest?.number ?? 1}…`
      : current.design === 'Review'
        ? `Revision ${latest?.number} is ready for review.`
        : `Revision ${latest?.number} approved${latest?.decidedBy ? ` by ${latest.decidedBy}` : ''}.`;

  return (
    <section className="design-panel" aria-label="Design and plan">
      <p>
        <strong>{label}</strong> <span className="muted">Simulated design (demo)</span>
      </p>
      {latest?.summary && current.design !== 'Designing' && (
        <p className="design-summary">{latest.summary}</p>
      )}

      {current.design === 'Review' && latest && current.canDecide && (
        <>
          <div className="inline-actions">
            <button
              className="primary-button"
              type="button"
              onClick={() => act(() => decideRevision(current, latest.number, true))}
            >
              Approve revision {latest.number}
            </button>
            <button
              className="secondary-button"
              type="button"
              onClick={() => setSendingBack((value) => !value)}
            >
              Send back for changes
            </button>
          </div>
          {sendingBack && (
            <div className="sub-form">
              <label htmlFor={`changes-${requirementId}`}>What should change?</label>
              <textarea
                id={`changes-${requirementId}`}
                rows={2}
                maxLength={500}
                value={changes}
                placeholder="For example: open the distal contact, thicken the lingual wall"
                onChange={(event) => setChanges(event.target.value)}
              />
              <button
                className="primary-button"
                type="button"
                disabled={!changes.trim()}
                onClick={() => act(() => decideRevision(current, latest.number, false, changes))}
              >
                Send back
              </button>
            </div>
          )}
        </>
      )}
      {current.design === 'Review' && !current.canDecide && (
        <p className="muted">A dentist or hygienist approves the design.</p>
      )}

      {current.canOrder ? (
        <button
          className="text-button"
          type="button"
          onClick={() => setOrdering((value) => !value)}
        >
          {current.design === 'Approved' ? 'Order a new design' : 'Change design service'}
        </button>
      ) : (
        current.cannotOrderReason && <p className="muted">{current.cannotOrderReason}</p>
      )}
      {ordering && (
        <div className="sub-form">
          <fieldset className="design-services">
            <legend>Design service</legend>
            {current.services.map((option) => (
              <label key={option.service} className="checkbox-row">
                <input
                  type="radio"
                  name={`service-${requirementId}`}
                  checked={service === option.service}
                  onChange={() => setService(option.service)}
                />
                <span>
                  <strong>{option.name}</strong>{' '}
                  <span className="muted">
                    {option.where} · {option.turnaround} ·{' '}
                    {option.fee ? `$${option.fee} per unit` : 'no fee'}
                  </span>
                </span>
              </label>
            ))}
          </fieldset>
          <label htmlFor={`instructions-${requirementId}`}>
            Instructions for the designer (optional)
          </label>
          <input
            id={`instructions-${requirementId}`}
            maxLength={500}
            value={instructions}
            onChange={(event) => setInstructions(event.target.value)}
          />
          {current.design === 'Approved' && (
            <p className="muted">
              The current approval is withdrawn; the new design needs its own approval.
            </p>
          )}
          <button
            className="primary-button"
            type="button"
            onClick={() => act(() => orderDesign(current, service, instructions))}
          >
            Order design
          </button>
        </div>
      )}

      {current.revisions.length > 0 && (
        <details className="design-history">
          <summary>Revisions ({current.revisions.length})</summary>
          <ol reversed aria-label="Design revisions">
            {current.revisions.map((revision) => (
              <li key={revision.id}>
                <strong>
                  Revision {revision.number} · {revision.serviceName}
                </strong>{' '}
                <span className="muted">
                  {revisionStatusText[revision.status]}
                  {revision.decidedBy && revision.status !== 'Replaced'
                    ? ` by ${revision.decidedBy}`
                    : ''}{' '}
                  · ordered {DateTime.fromISO(revision.orderedAt).toFormat('MMM d, h:mm a')}
                  {revision.orderedBy ? ` by ${revision.orderedBy}` : ''}
                  {revision.fee ? ` · $${revision.fee}` : ''}
                </span>
                {revision.changeRequest && <div>Asked to change: {revision.changeRequest}</div>}
                {revision.instructions && (
                  <div className="muted">Instructions: {revision.instructions}</div>
                )}
              </li>
            ))}
          </ol>
        </details>
      )}
    </section>
  );
}

/** The one thing to do next for this case, as a button, or why it has to wait. */
function NextStep({
  item,
  zone,
  step,
}: {
  item: BoardCase;
  zone: string;
  step: (kind: StepKind, item: BoardCase) => void;
}) {
  const ready = nextStep(item);
  // A job step that isn't possible yet still shows, with what it is waiting on.
  const waiting = !ready && item.next && !item.next.ready ? item.next : null;
  const done = item.stage === 'Ready' || item.stage === 'Fitted';
  if (!ready && !waiting) {
    if (!done) return null;
    return (
      <div className="case-next done">
        <span>
          {item.stage === 'Fitted'
            ? 'Fitted. Nothing left to do.'
            : 'Ready. It is marked fitted at the fitting visit.'}
        </span>
      </div>
    );
  }
  const who = (ready ? item.next : waiting)?.staffName;
  return (
    <div className="case-next">
      <div>
        <span className="case-next-label">Next step</span>
        <strong>{ready ? ready.label : waiting!.label}</strong>
        {who && <span className="muted"> · {who}</span>}
        {waiting && (
          <span className="case-next-wait">
            {waiting.waitingOn ?? 'Not yet'}
            {waiting.until ? ` (${whenLabel(waiting.until, zone)})` : ''}
          </span>
        )}
      </div>
      {ready?.kind === 'design' ? (
        <span className="muted">Approve or ask for changes below.</span>
      ) : (
        <button
          type="button"
          className="primary-button"
          disabled={!ready}
          onClick={() => ready && step(ready.kind, item)}
        >
          {ready ? ready.label : 'Waiting'}
        </button>
      )}
    </div>
  );
}
