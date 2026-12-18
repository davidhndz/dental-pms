import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { Link } from 'react-router';
import type { StaffSession } from '../auth/staff-session';
import { dateTimeInput, displayAppointmentDate, resolveStart } from '../scheduling/schedule-time';
import {
  loadJobs,
  loadRequirements,
  loadSetup,
  loadTreatments,
  loadVisits,
  productionKey,
  productionPost,
  productionPut,
  type JobRow,
  type ProductionSetup,
  type Requirement,
} from './production-api';
import { ProductionRecommendations } from './ProductionRecommendations';
import { ProductionTimeline } from './ProductionTimeline';
import { ProductionSetupPanel } from './ProductionSetupPanel';
import { Choice, field, readForm, type Submit } from './production-form';

export function ProductionPage({ session }: { session: StaffSession }) {
  const [tab, setTab] = useState('queue');
  const [focusedRequirement, setFocusedRequirement] = useState<string>();
  const queryClient = useQueryClient();
  const mutation = useMutation({
    mutationFn: (action: () => Promise<unknown>) => action(),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: productionKey }),
  });
  // Ignore repeat submits while a save runs instead of disabling the page, which would drop keyboard focus.
  const run: Submit = (action) => {
    if (!mutation.isPending) {
      mutation.mutate(action);
    }
  };
  const { isSuccess: saved, reset: dismissNotice } = mutation;
  useEffect(() => {
    if (!saved) {
      return;
    }

    const timer = window.setTimeout(dismissNotice, 4000);
    return () => window.clearTimeout(timer);
  }, [saved, dismissNotice]);
  const setup = useQuery({
    queryKey: [...productionKey, 'setup'],
    queryFn: ({ signal }) => loadSetup(signal),
  });
  const jobs = useQuery({
    queryKey: [...productionKey, 'jobs'],
    queryFn: ({ signal }) => loadJobs(signal),
  });
  const requirements = useQuery({
    queryKey: [...productionKey, 'requirements'],
    queryFn: ({ signal }) => loadRequirements(signal),
  });
  const admin = session.roles.includes('Administrator');

  return (
    <main className="workspace-content">
      <div className="page-heading">
        <h1>Production</h1>
      </div>
      <nav className="workspace-tabs" aria-label="Production views">
        <button
          type="button"
          className={tab === 'queue' ? 'selected' : ''}
          aria-pressed={tab === 'queue'}
          onClick={() => setTab('queue')}
        >
          Queue
        </button>
        <button
          type="button"
          className={tab === 'timeline' ? 'selected' : ''}
          aria-pressed={tab === 'timeline'}
          onClick={() => setTab('timeline')}
        >
          Timeline
        </button>
        <button
          type="button"
          className={tab === 'recommendations' ? 'selected' : ''}
          aria-pressed={tab === 'recommendations'}
          onClick={() => setTab('recommendations')}
        >
          Recommendations
        </button>
        {admin && (
          <button
            type="button"
            className={tab === 'setup' ? 'selected' : ''}
            aria-pressed={tab === 'setup'}
            onClick={() => setTab('setup')}
          >
            Equipment and staff
          </button>
        )}
      </nav>
      {(setup.isPending || jobs.isPending || requirements.isPending) && (
        <p role="status">Loading production…</p>
      )}
      {(setup.isError || jobs.isError || requirements.isError) && (
        <p role="alert">Unable to load production data.</p>
      )}
      {mutation.isError && (
        <p className="error" role="alert">
          {mutation.error.message}
        </p>
      )}
      {mutation.isSuccess && <p role="status">Production updated.</p>}
      {setup.data && jobs.data && requirements.data && (
        <fieldset
          className="production-workspace"
          aria-label="Production workspace"
          aria-busy={mutation.isPending}
        >
          {tab === 'setup' && admin ? (
            <ProductionSetupPanel setup={setup.data} submit={run} />
          ) : tab === 'recommendations' ? (
            <ProductionRecommendations openQueue={() => setTab('queue')} />
          ) : tab === 'timeline' ? (
            <ProductionTimeline
              zone={setup.data.timezone}
              openRequirement={(id) => {
                setFocusedRequirement(id);
                setTab('queue');
                requestAnimationFrame(() => document.getElementById(`production-${id}`)?.focus());
              }}
            />
          ) : (
            <>
              <TodaysWork
                jobs={jobs.data}
                requirements={requirements.data}
                actor={session.staffId}
                open={(id) => {
                  setFocusedRequirement(id);
                  requestAnimationFrame(() => document.getElementById(`production-${id}`)?.focus());
                }}
              />
              <details className="panel">
                <summary>Advanced: create fabrication requirement manually</summary>
                <RequirementForm zone={setup.data.timezone} submit={run} />
              </details>
              {requirements.data.length === 0 && <p>No fabrication requirements yet.</p>}
              {requirements.data.map(
                ({ requirement, procedureName, toothNumber, patientId, patientName }) => {
                  const attempts = jobs.data.filter(
                    ({ job }) => job.fabricationRequirementId === requirement.id,
                  );
                  const latest = attempts.reduce<JobRow | undefined>(
                    (last, row) =>
                      !last || row.job.attemptNumber > last.job.attemptNumber ? row : last,
                    undefined,
                  );
                  return (
                    <section
                      className="panel production-requirement"
                      key={requirement.id}
                      id={`production-${requirement.id}`}
                      tabIndex={focusedRequirement === requirement.id ? -1 : undefined}
                    >
                      <h2>
                        {procedureName}
                        {toothNumber ? ` · Tooth ${toothNumber}` : ''}
                      </h2>
                      <p>
                        <Link to={`/patients/${patientId}`}>{patientName}</Link> ·{' '}
                        {requirement.compatibilityTag}
                        {requirement.requiredBy &&
                          ` · Due ${displayAppointmentDate(requirement.requiredBy, setup.data.timezone)}`}
                        {requirement.deliveryAppointmentId && ' · Delivery visit linked'}
                      </p>
                      {requirement.inputReadyAt ? (
                        <p>
                          Input confirmed{' '}
                          {displayAppointmentDate(requirement.inputReadyAt, setup.data.timezone)}
                        </p>
                      ) : (
                        <button
                          className="secondary-button"
                          onClick={() =>
                            run(() =>
                              productionPost(`requirements/${requirement.id}/confirm-input`, {
                                version: requirement.version,
                              }),
                            )
                          }
                        >
                          Confirm input
                        </button>
                      )}
                      <details>
                        <summary>Edit due time or delivery visit</summary>
                        <RequirementForm
                          key={requirement.version}
                          zone={setup.data.timezone}
                          submit={run}
                          requirement={requirement}
                        />
                      </details>
                      {(!latest || ['Failed', 'Cancelled'].includes(latest.job.status)) && (
                        <details>
                          <summary>
                            {latest ? 'Queue replacement attempt' : 'Queue print job'}
                          </summary>
                          <form
                            className="production-form"
                            onSubmit={(event) => {
                              const data = readForm(event);
                              run(() =>
                                productionPost('jobs', {
                                  requirementId: requirement.id,
                                  estimates: readEstimates(data),
                                }),
                              );
                            }}
                          >
                            <Estimates />
                            <button className="primary-button">
                              {latest ? 'Queue replacement' : 'Queue job'}
                            </button>
                          </form>
                        </details>
                      )}
                      {attempts.map((row) => (
                        <JobCard
                          key={row.job.version}
                          row={row}
                          setup={setup.data!}
                          tag={requirement.compatibilityTag}
                          actor={session.staffId}
                          admin={admin}
                          submit={run}
                        />
                      ))}
                    </section>
                  );
                },
              )}
            </>
          )}
        </fieldset>
      )}
    </main>
  );
}

function RequirementForm({
  zone,
  submit,
  requirement,
}: {
  zone: string;
  submit: Submit;
  requirement?: Requirement;
}) {
  const [treatment, setTreatment] = useState(requirement?.treatmentItemId ?? '');
  const [error, setError] = useState('');
  const treatments = useQuery({
    queryKey: [...productionKey, 'treatments'],
    queryFn: ({ signal }) => loadTreatments(signal),
    enabled: !requirement,
  });
  const visits = useQuery({
    queryKey: [...productionKey, 'visits', treatment],
    queryFn: ({ signal }) => loadVisits(treatment, signal),
    enabled: !!treatment,
  });
  return (
    <form
      className="production-form"
      onSubmit={(event) => {
        const data = readForm(event);
        const entered = field(data, 'due');
        const due = entered ? resolveStart(entered, zone) : null;
        if (entered && !due)
          return setError('Enter an unambiguous due time in the practice timezone.');
        setError('');
        const body = {
          treatmentItemId: treatment,
          requiredBy: due,
          deliveryAppointmentId: field(data, 'visit') || null,
          compatibilityTag: requirement?.compatibilityTag ?? field(data, 'tag'),
          version: requirement?.version,
        };
        submit(() =>
          requirement
            ? productionPut(`requirements/${requirement.id}`, body)
            : productionPost('requirements', body),
        );
      }}
    >
      {!requirement && (
        <>
          <label>
            Accepted treatment
            <select
              required
              value={treatment}
              onChange={(event) => setTreatment(event.target.value)}
            >
              <option value="">Select treatment</option>
              {treatments.data?.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.procedureName} {item.toothNumber ? `· Tooth ${item.toothNumber}` : ''} ·{' '}
                  {item.patientName}
                </option>
              ))}
            </select>
          </label>
          <label>
            Compatibility tag
            <input name="tag" required maxLength={60} />
          </label>
        </>
      )}
      <label>
        Due time ({zone})
        <input
          name="due"
          type="datetime-local"
          defaultValue={requirement?.requiredBy ? dateTimeInput(requirement.requiredBy, zone) : ''}
        />
      </label>
      <label>
        Delivery visit
        <select
          key={`${treatment}-${visits.data?.length ?? 0}`}
          name="visit"
          defaultValue={requirement?.deliveryAppointmentId ?? ''}
        >
          <option value="">No delivery visit</option>
          {requirement?.deliveryAppointmentId &&
            !visits.data?.some((item) => item.id === requirement.deliveryAppointmentId) && (
              <option value={requirement.deliveryAppointmentId}>Previously linked visit</option>
            )}
          {visits.data?.map((item) => (
            <option key={item.id} value={item.id}>
              {displayAppointmentDate(item.scheduledStart, zone)}
            </option>
          ))}
        </select>
      </label>
      {(error || visits.isError || treatments.isError) && (
        <p className="error" role="alert">
          {error || 'Unable to load treatment or visit choices.'}
        </p>
      )}
      <button className="primary-button">Save requirement</button>
    </form>
  );
}

function JobCard({
  row,
  setup,
  tag,
  actor,
  admin,
  submit,
}: {
  row: JobRow;
  setup: ProductionSetup;
  tag: string;
  actor: string;
  admin: boolean;
  submit: Submit;
}) {
  const { job, tasks } = row;
  const [error, setError] = useState('');
  const [reason, setReason] = useState('');
  const current = tasks.filter((task) => task.status !== 'Cancelled');
  const staffFor = (type: string) => current.find((task) => task.type === type)?.staffId;
  const acting = (type: string) => staffFor(type) === actor;
  const terminal = ['Failed', 'Cancelled'].includes(job.status);
  const occupied = !!job.actualSetupAt && !job.actualReleaseAt;
  const call = (action: string) =>
    submit(() => productionPost(`jobs/${job.id}/${action}`, { version: job.version, reason }));
  const button = (text: string, action: string) => (
    <button className="secondary-button" onClick={() => call(action)}>
      {text}
    </button>
  );
  const canEnd = admin || !job.actualSetupAt || tasks.some((task) => task.staffId === actor);
  const canReleaseFailed = setup.qualifications.some(
    (item) => item.staffId === actor && item.taskType === 'Unload' && item.compatibilityTag === tag,
  );
  const displayedTasks = terminal ? tasks : current;
  const canPlan = job.status === 'Queued' || job.status === 'Scheduled';
  const printer = setup.printers.find((item) => item.id === job.printerId);

  return (
    <article className="production-attempt">
      <h3>
        Attempt {job.attemptNumber} · {statusLabel(job.status)}
      </h3>
      <p>
        {printer?.name ?? 'Printer unassigned'}
        {occupied && ' · Printer occupied'}
        {job.predictedReadyAt &&
          ` · Estimated ready ${displayAppointmentDate(job.predictedReadyAt, setup.timezone)}`}
        {job.actualReadyAt &&
          ` · Confirmed ready ${displayAppointmentDate(job.actualReadyAt, setup.timezone)}`}
        {job.actualReleaseAt &&
          ` · Released ${displayAppointmentDate(job.actualReleaseAt, setup.timezone)}`}
      </p>
      {job.outcomeReason && <p>{job.outcomeReason}</p>}
      {!!displayedTasks.length && (
        <ul className="record-list">
          {displayedTasks.map((task) => (
            <li key={task.id}>
              {statusLabel(task.type)} ·{' '}
              {setup.staff.find((staff) => staff.id === task.staffId)?.name ?? 'Inactive staff'} ·{' '}
              {statusLabel(task.status)}
              {' · '}
              {displayAppointmentDate(task.plannedStart, setup.timezone)}
            </li>
          ))}
        </ul>
      )}
      {canPlan && (
        <details>
          <summary>{job.status === 'Queued' ? 'Plan job' : 'Reschedule job'}</summary>
          <form
            className="production-form"
            onSubmit={(event) => {
              const data = readForm(event);
              const start = resolveStart(field(data, 'start'), setup.timezone);
              const unload = field(data, 'unloadStart');
              const unloadStart = unload ? resolveStart(unload, setup.timezone) : null;
              if (unload && !unloadStart) return setError('Enter an unambiguous unload time.');
              const finishing = field(data, 'postProcessStart');
              const postProcessStart = finishing ? resolveStart(finishing, setup.timezone) : null;
              if (finishing && !postProcessStart)
                return setError('Enter an unambiguous post-processing time.');
              if (!start) return setError('Enter an unambiguous start in the practice timezone.');
              setError('');
              submit(() =>
                productionPost(
                  `jobs/${job.id}/${job.status === 'Queued' ? 'schedule' : 'reschedule'}`,
                  {
                    version: job.version,
                    start,
                    unloadStart,
                    postProcessStart,
                    estimates: readEstimates(data),
                    printerId: field(data, 'printer'),
                    stationId: field(data, 'station'),
                    setupStaffId: field(data, 'Setup'),
                    unloadStaffId: field(data, 'Unload'),
                    postProcessStaffId: field(data, 'PostProcess'),
                  },
                ),
              );
            }}
          >
            <label>
              Setup start ({setup.timezone})
              <input
                name="start"
                type="datetime-local"
                required
                defaultValue={
                  job.plannedStart ? dateTimeInput(job.plannedStart, setup.timezone) : ''
                }
              />
            </label>
            <label>
              Unload start ({setup.timezone}, optional)
              <input
                name="unloadStart"
                type="datetime-local"
                defaultValue={
                  current.find((task) => task.type === 'Unload')?.plannedStart
                    ? dateTimeInput(
                        current.find((task) => task.type === 'Unload')!.plannedStart,
                        setup.timezone,
                      )
                    : ''
                }
              />
            </label>
            <label>
              Post-processing start ({setup.timezone}, optional)
              <input
                name="postProcessStart"
                type="datetime-local"
                defaultValue={
                  current.find((task) => task.type === 'PostProcess')?.plannedStart
                    ? dateTimeInput(
                        current.find((task) => task.type === 'PostProcess')!.plannedStart,
                        setup.timezone,
                      )
                    : ''
                }
              />
            </label>
            <Choice
              label="Printer"
              name="printer"
              selected={job.printerId}
              items={setup.printers.filter(
                (item) => item.active && item.compatibilityTags.includes(tag),
              )}
            />
            <Choice
              label="Station"
              name="station"
              selected={current.find((task) => task.type === 'PostProcess')?.stationId}
              items={setup.stations.filter((item) => item.active)}
            />
            {(['Setup', 'Unload', 'PostProcess'] as const).map((type) => (
              <Choice
                key={type}
                label={`${statusLabel(type)} staff`}
                name={type}
                selected={staffFor(type)}
                items={setup.staff.filter((staff) =>
                  setup.qualifications.some(
                    (item) =>
                      item.staffId === staff.id &&
                      item.taskType === type &&
                      item.compatibilityTag === tag,
                  ),
                )}
              />
            ))}
            <Estimates job={job} />
            {error && (
              <p className="error" role="alert">
                {error}
              </p>
            )}
            <button className="primary-button">Save production plan</button>
          </form>
        </details>
      )}
      {job.status === 'Queued' && (
        <details>
          <summary>Edit estimates</summary>
          <form
            className="production-form"
            onSubmit={(event) => {
              const data = readForm(event);
              submit(() =>
                productionPut(`jobs/${job.id}/estimates`, {
                  version: job.version,
                  estimates: readEstimates(data),
                }),
              );
            }}
          >
            <Estimates job={job} />
            <button className="primary-button">Save estimates</button>
          </form>
        </details>
      )}
      <div className="form-actions">
        {job.status === 'Scheduled' && acting('Setup') && button('Start setup', 'start-setup')}
        {job.status === 'Setup' &&
          acting('Setup') &&
          button('Confirm setup and start print', 'start-print')}
        {job.status === 'Printing' &&
          acting('Unload') &&
          button('Confirm print complete', 'finish-print')}
        {job.status === 'AwaitingUnload' &&
          acting('Unload') &&
          (current.some((task) => task.type === 'Unload' && task.status === 'InProgress')
            ? button('Confirm physical release', 'release')
            : button('Start unload', 'start-unload'))}
        {terminal && occupied && canReleaseFailed && button('Confirm physical release', 'release')}
        {job.status === 'PostProcessing' &&
          acting('PostProcess') &&
          (current.some((task) => task.type === 'PostProcess' && task.status === 'InProgress')
            ? button('Confirm completed and ready', 'confirm-ready')
            : button('Start post-processing', 'start-post-process'))}
      </div>
      {canEnd && !terminal && job.status !== 'Ready' && (
        <details>
          <summary>End attempt</summary>
          <label>
            Reason
            <input
              value={reason}
              onChange={(event) => setReason(event.target.value)}
              maxLength={240}
            />
          </label>
          <div className="form-actions">
            {job.actualSetupAt && (
              <button
                className="secondary-button"
                disabled={!reason.trim()}
                onClick={() => call('fail')}
              >
                Mark failed
              </button>
            )}
            <button
              className="secondary-button"
              disabled={!reason.trim()}
              onClick={() => call('cancel')}
            >
              Cancel attempt
            </button>
          </div>
        </details>
      )}
    </article>
  );
}

const nextAction: Record<string, [string, string]> = {
  Scheduled: ['Setup', 'Start setup'],
  Setup: ['Setup', 'Start the print'],
  Printing: ['Unload', 'Confirm the print finished'],
  AwaitingUnload: ['Unload', 'Unload the printer'],
  PostProcessing: ['PostProcess', 'Wash and cure'],
};

/** The physical steps waiting on the signed-in person, in the order the printer needs them. */
function TodaysWork({
  jobs,
  requirements,
  actor,
  open,
}: {
  jobs: JobRow[];
  requirements: { requirement: { id: string }; procedureName: string; patientName: string }[];
  actor: string;
  open: (requirementId: string) => void;
}) {
  const items = jobs
    .flatMap(({ job, tasks }) => {
      const next = nextAction[job.status];
      const mine =
        next &&
        tasks.some(
          (task) => task.type === next[0] && task.staffId === actor && task.status !== 'Cancelled',
        );
      const requirement = requirements.find(
        (item) => item.requirement.id === job.fabricationRequirementId,
      );
      return mine && requirement ? [{ job, label: next[1], requirement }] : [];
    })
    .sort((a, b) => (a.job.plannedStart ?? '').localeCompare(b.job.plannedStart ?? ''));
  if (!items.length) return null;

  return (
    <section className="panel todays-work" aria-label="Today's work">
      <h2>Today&apos;s work</h2>
      <ul className="record-list">
        {items.map(({ job, label, requirement }) => (
          <li key={job.id}>
            <strong>{label}</strong> · {requirement.procedureName} · {requirement.patientName}{' '}
            <button
              className="text-button"
              type="button"
              onClick={() => open(requirement.requirement.id)}
            >
              Open
            </button>
          </li>
        ))}
      </ul>
    </section>
  );
}

function statusLabel(value: string) {
  return value.replace(/([a-z])([A-Z])/g, '$1 $2');
}

const durationFields = [
  ['setup', 'Setup', 'setupMinutes', 10],
  ['print', 'Print', 'printMinutes', 45],
  ['unload', 'Unload', 'unloadMinutes', 5],
  ['postProcess', 'Post-processing', 'postProcessMinutes', 20],
] as const;

function Estimates({ job }: { job?: JobRow['job'] }) {
  return (
    <>
      {durationFields.map(([name, label, property, fallback]) => (
        <label key={name}>
          {label} minutes
          <input
            name={name}
            required
            type="number"
            min={1}
            max={1440}
            defaultValue={job?.[property] ?? fallback}
          />
        </label>
      ))}
    </>
  );
}

function readEstimates(data: FormData) {
  return Object.fromEntries(durationFields.map(([name]) => [name, Number(field(data, name))]));
}
