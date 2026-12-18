import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '../../lib/http';
import { applyProposal, generateProposal, productionKey, type BoardCase } from './production-api';
import { whenLabel } from './production-labels';

/** Plain-language versions of the planner's reasons. Anything unrecognised is shown as written. */
function reason(text: string) {
  if (text.startsWith('Confirm approved fabrication input'))
    return 'The scan has not been confirmed yet.';
  if (text.startsWith('No continuous printer window'))
    return 'No compatible printer has an open stretch long enough in the next 7 days.';
  if (text.startsWith('No qualified setup operator'))
    return 'No qualified person is free to set up the printer.';
  if (text.startsWith('No qualified unload operator'))
    return 'No qualified person is free to unload it in time.';
  return text;
}

/** One button that plans every waiting case, shows what it would do in plain words, and applies it on request. */
export function ScheduleWaiting({ waiting, cases }: { waiting: number; cases: BoardCase[] }) {
  const queryClient = useQueryClient();
  const plan = useMutation({ mutationFn: generateProposal });
  const apply = useMutation({
    mutationFn: applyProposal,
    onSuccess: async () => {
      plan.reset();
      await queryClient.invalidateQueries({ queryKey: productionKey });
    },
    onError: (error) => {
      if (error instanceof ApiError && error.code === 'STALE_PROPOSAL') plan.mutate();
    },
  });
  const proposal = plan.data;
  const zone = proposal?.timezone ?? 'UTC';
  const caseFor = (jobId: string) => cases.find((item) => item.jobId === jobId);
  const name = (jobId: string, fallback: string) => {
    const found = caseFor(jobId);
    return found ? `${found.appliance} for ${found.patientName}` : fallback;
  };
  const stale = apply.error instanceof ApiError && apply.error.code === 'STALE_PROPOSAL';
  const failure = [plan.error, apply.error].find((error) => error && !stale);

  if (!waiting && !proposal) return null;

  return (
    <section className="panel schedule-waiting" aria-label="Schedule waiting cases">
      <div className="section-heading">
        <div>
          <h2>
            {waiting} {waiting === 1 ? 'case is' : 'cases are'} waiting for a print time
          </h2>
          <p className="muted">
            The system picks the printer, the people and the times. You review before anything is
            booked.
          </p>
        </div>
        {!proposal && (
          <button
            className="primary-button"
            type="button"
            disabled={plan.isPending}
            onClick={() => plan.mutate()}
          >
            {plan.isPending ? 'Finding times…' : 'Schedule waiting cases'}
          </button>
        )}
      </div>
      {stale && (
        <p className="muted" role="status">
          Availability changed, so the plan was refreshed. Review it again.
        </p>
      )}
      {failure && (
        <p className="error" role="alert">
          {failure instanceof ApiError ? failure.message : 'Unable to plan right now.'}
        </p>
      )}
      {proposal && (
        <div className="plan-card" aria-label="Proposed schedule">
          {proposal.result.plans.length === 0 && (
            <p>No case could be placed in the next seven days.</p>
          )}
          <ul className="record-list">
            {proposal.result.plans.map((item) => (
              <li key={item.jobId}>
                <strong>{name(item.jobId, item.label)}</strong>
                <br />
                {item.printerName}, starts {whenLabel(item.start, zone)}, ready{' '}
                {whenLabel(item.ready, zone)}
                {item.deadline && item.slackMinutes !== null && item.slackMinutes < 0 && (
                  <span className="error"> · after the needed time</span>
                )}
              </li>
            ))}
          </ul>
          {proposal.result.unresolved.length > 0 && (
            <>
              <h3>Could not be placed</h3>
              <ul className="record-list">
                {proposal.result.unresolved.map((item) => (
                  <li key={item.jobId}>
                    <strong>{name(item.jobId, item.label)}</strong>
                    <br />
                    {reason(item.reason)}
                  </li>
                ))}
              </ul>
            </>
          )}
          <div className="form-actions">
            {proposal.result.plans.length > 0 && (
              <button
                className="primary-button"
                type="button"
                disabled={apply.isPending}
                onClick={() => apply.mutate(proposal.id)}
              >
                {apply.isPending ? 'Scheduling…' : `Schedule ${proposal.result.plans.length}`}
              </button>
            )}
            <button className="secondary-button" type="button" onClick={() => plan.reset()}>
              Not now
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
