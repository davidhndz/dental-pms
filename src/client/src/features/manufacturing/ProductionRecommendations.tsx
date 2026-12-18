import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { ApiError } from '../../lib/http';
import { displayAppointmentDate } from '../scheduling/schedule-time';
import { applyProposal, generateProposal, productionKey, reviewProposal } from './production-api';

export function ProductionRecommendations({ openQueue }: { openQueue: () => void }) {
  const queryClient = useQueryClient();
  const [approved, setApproved] = useState(false);
  const generate = useMutation({
    mutationFn: generateProposal,
    onMutate: () => {
      apply.reset();
      setApproved(false);
    },
  });
  const proposal = generate.data;
  const review = useQuery({
    queryKey: [...productionKey, 'recommendations', proposal?.id],
    queryFn: ({ signal }) => reviewProposal(proposal!.id, signal),
    enabled: !!proposal && !generate.isPending,
    retry: false,
    refetchInterval: 10_000,
  });
  const apply = useMutation({
    mutationFn: applyProposal,
    onSuccess: () => {
      setApproved(false);
      void queryClient.invalidateQueries({ queryKey: productionKey });
    },
  });
  const stale = [review.error, apply.error].some(
    (error) => error instanceof ApiError && error.code === 'STALE_PROPOSAL',
  );
  const time = (value: string) => displayAppointmentDate(value, proposal?.timezone ?? 'UTC');

  return (
    <section aria-label="Scheduling recommendations">
      <h2>Scheduling recommendations</h2>
      <p>
        Compare feasible assignments for queued jobs over the next seven days. Review the proposed
        work before applying it.
      </p>
      <button
        type="button"
        className="primary-button"
        disabled={generate.isPending || apply.isPending}
        onClick={() => generate.mutate()}
      >
        {generate.isPending
          ? 'Comparing slots…'
          : proposal
            ? 'Regenerate recommendations'
            : 'Generate recommendations'}
      </button>
      {generate.isError && (
        <p className="error" role="alert">
          {generate.error.message}
        </p>
      )}
      {apply.isSuccess && (
        <p role="status">
          Proposed jobs were scheduled. Open the queue or timeline to review them.
        </p>
      )}
      {!apply.isSuccess && (stale || review.isError || apply.isError) && (
        <p className="error" role="alert">
          {stale
            ? 'This proposal is stale or expired. Regenerate to review current availability.'
            : (apply.error?.message ?? review.error?.message)}
        </p>
      )}
      {proposal && !apply.isSuccess && (
        <>
          <p>
            Planning window {time(proposal.from)} to {time(proposal.to)} · Expires{' '}
            {time(proposal.expiresAt)}
          </p>
          <h3>Proposed assignments</h3>
          {proposal.result.plans.length === 0 && <p>No feasible assignments in this proposal.</p>}
          <ul className="record-list">
            {proposal.result.plans.map((plan) => (
              <li key={plan.jobId}>
                <strong>{plan.label}</strong>
                <dl className="production-recommendation-details">
                  <div>
                    <dt>Printer</dt>
                    <dd>
                      {plan.printerName} · {Math.round(plan.occupiedMinutes)} min occupied ·{' '}
                      {plan.printMinutes} min printing
                    </dd>
                  </div>
                  <div>
                    <dt>Setup</dt>
                    <dd>
                      {plan.setupStaffName} · {time(plan.start)}
                    </dd>
                  </div>
                  <div>
                    <dt>Unload</dt>
                    <dd>
                      {plan.unloadStaffName} · {time(plan.unloadStart)} ·{' '}
                      {Math.round(plan.waitingMinutes)} min waiting
                    </dd>
                  </div>
                  <div>
                    <dt>Post-processing</dt>
                    <dd>
                      {plan.postProcessStaffName} · {plan.stationName} ·{' '}
                      {time(plan.postProcessStart)}
                    </dd>
                  </div>
                  <div>
                    <dt>Predicted ready</dt>
                    <dd>{time(plan.ready)}</dd>
                  </div>
                  {plan.deadline && (
                    <div>
                      <dt>Deadline</dt>
                      <dd>{time(plan.deadline)}</dd>
                    </div>
                  )}
                </dl>
                <p
                  className={
                    plan.slackMinutes !== null && plan.slackMinutes < 0 ? 'error' : undefined
                  }
                >
                  {plan.slackMinutes === null
                    ? 'No deadline set.'
                    : plan.slackMinutes < 0
                      ? `${Math.round(-plan.slackMinutes)} min past deadline.`
                      : `${Math.round(plan.slackMinutes)} min before the deadline.`}{' '}
                  Selected from {plan.comparedCandidates} feasible{' '}
                  {plan.comparedCandidates === 1 ? 'slot' : 'slots'} by deadline, printer wait, and
                  ready time.
                </p>
              </li>
            ))}
          </ul>
          {!!proposal.result.unresolved.length && (
            <>
              <h3>Unresolved jobs</h3>
              <p className="muted">
                Resolve these in the{' '}
                <button type="button" className="text-button" onClick={openQueue}>
                  queue
                </button>
                , then regenerate.
              </p>
              <ul className="record-list">
                {proposal.result.unresolved.map((job) => (
                  <li key={job.jobId}>
                    <strong>{job.label}</strong> · {job.reason}
                  </li>
                ))}
              </ul>
            </>
          )}
          {!!proposal.printers.length && (
            <>
              <h3>Printer occupation with this plan</h3>
              <ul className="record-list">
                {proposal.printers.map((printer, index) => (
                  <li key={index}>
                    {printer.name} · {printer.occupiedMinutes} of {printer.availableMinutes}{' '}
                    configured available min
                    {printer.occupationRatio === null
                      ? ''
                      : ` · ${Math.round(printer.occupationRatio * 100)}%`}
                  </li>
                ))}
              </ul>
            </>
          )}
          {!!proposal.result.plans.length && (
            <div className="form-actions">
              <label>
                <input
                  type="checkbox"
                  checked={approved}
                  onChange={(event) => setApproved(event.target.checked)}
                />{' '}
                Confirm these assignments
              </label>
              <button
                type="button"
                className="primary-button"
                disabled={
                  !approved || !review.isSuccess || stale || apply.isPending || generate.isPending
                }
                onClick={() => apply.mutate(proposal.id)}
              >
                {apply.isPending ? 'Applying…' : 'Apply proposal'}
              </button>
            </div>
          )}
        </>
      )}
    </section>
  );
}
