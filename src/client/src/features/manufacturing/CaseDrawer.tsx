import { Link } from 'react-router';
import { ApplianceOrderPanel } from '../orders/ApplianceOrderPanel';
import type { TreatmentItem } from '../treatments/treatment-api';
import type { BoardCase, JobRow, ProductionSetup, Requirement } from './production-api';
import { RequirementPanel } from './ProductionPage';
import { inProgress, stageLabel, whenLabel } from './production-labels';
import type { Submit } from './production-form';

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
      <p>
        <Link to={`/patients/${item.patientId}`}>{item.patientName}</Link>
        {item.toothNumber ? ` · tooth ${item.toothNumber}` : ''}
      </p>
      <p>
        <span className={`stage-chip stage-${item.stage}`}>{stageLabel[item.stage]}</span>
        {inProgress(item.stage) && <span className="muted"> {item.progress}% done</span>}
      </p>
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
      <dl className="case-facts-list">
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
          <h3>Steps</h3>
          <ol className="case-steps">
            {item.steps.map((step) => (
              <li key={step.type} className={step.status === 'Completed' ? 'done' : undefined}>
                <strong>{stepLabel[step.type] ?? step.type}</strong> · {step.staffName}
                <br />
                {whenLabel(step.start, zone)}
                {step.status === 'Completed'
                  ? ' · done'
                  : step.status === 'InProgress'
                    ? ' · in progress'
                    : ''}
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
