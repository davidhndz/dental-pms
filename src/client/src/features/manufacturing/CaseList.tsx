import { useState } from 'react';
import { Link } from 'react-router';
import type { BoardCase } from './production-api';
import { clockLabel, inProgress, stageLabel, whenLabel } from './production-labels';

export type CaseActions = {
  zone: string;
  actor: string;
  selectedId: string | undefined;
  select: (id: string) => void;
  advance: (item: BoardCase) => void;
  reprint: (item: BoardCase) => void;
  confirmScan: (item: BoardCase) => void;
  order: (item: BoardCase) => void;
};

const sections = [
  { key: 'attention', title: 'Needs attention', open: true },
  { key: 'order', title: 'Needs an order', open: true },
  { key: 'production', title: 'In production', open: true },
  { key: 'ready', title: 'Ready for fitting', open: true },
  { key: 'fitted', title: 'Recently fitted', open: false },
] as const;

export type CaseFilter = 'attention' | 'order' | 'waiting' | 'printing' | 'ready' | null;

export function sectionOf(item: BoardCase): (typeof sections)[number]['key'] {
  if (item.stage === 'Fitted') return 'fitted';
  if (item.attention || item.stage === 'Failed') return 'attention';
  if (item.stage === 'NeedsOrder') return 'order';
  if (item.stage === 'Ready') return 'ready';
  return 'production';
}

export function matches(item: BoardCase, filter: CaseFilter) {
  switch (filter) {
    case 'attention':
      return sectionOf(item) === 'attention';
    case 'order':
      return item.stage === 'NeedsOrder';
    case 'waiting':
      return item.stage === 'Waiting' || item.stage === 'Scheduled';
    case 'printing':
      return inProgress(item.stage);
    case 'ready':
      return item.stage === 'Ready';
    default:
      return true;
  }
}

export function CaseList({ cases, actions }: { cases: BoardCase[]; actions: CaseActions }) {
  return (
    <div className="case-list">
      {sections.map((section) => {
        const rows = cases
          .filter((item) => sectionOf(item) === section.key)
          .sort(
            (a, b) =>
              Number(b.next?.staffId === actions.actor) -
                Number(a.next?.staffId === actions.actor) ||
              (a.readyAt ?? a.plannedStart ?? a.patientName).localeCompare(
                b.readyAt ?? b.plannedStart ?? b.patientName,
              ),
          );
        if (!rows.length) return null;
        return (
          <Section key={section.key} title={section.title} count={rows.length} open={section.open}>
            <ul className="case-rows">
              {rows.map((item) => (
                <CaseRow key={item.id} item={item} actions={actions} />
              ))}
            </ul>
          </Section>
        );
      })}
      {cases.length === 0 && <p className="muted">No appliances match.</p>}
    </div>
  );
}

function Section({
  title,
  count,
  open,
  children,
}: {
  title: string;
  count: number;
  open: boolean;
  children: React.ReactNode;
}) {
  const [expanded, setExpanded] = useState(open);
  return (
    <section className="case-section">
      <h2>
        <button type="button" aria-expanded={expanded} onClick={() => setExpanded(!expanded)}>
          {title} <span className="count">{count}</span>
        </button>
      </h2>
      {expanded && children}
    </section>
  );
}

function CaseRow({ item, actions }: { item: BoardCase; actions: CaseActions }) {
  const { zone, actor } = actions;
  const mine = item.next?.canAct ?? item.next?.staffId === actor;
  const facts = [
    item.printer,
    item.telemetryPercent != null ? `Printer reports ${item.telemetryPercent}%` : null,
    item.stage === 'Scheduled' && item.plannedStart
      ? `Starts ${whenLabel(item.plannedStart, zone)}`
      : null,
    item.stage !== 'Ready' && item.stage !== 'Fitted' && item.readyAt
      ? `Ready ${whenLabel(item.readyAt, zone)}`
      : null,
    item.fittingStart ? `Fitting ${whenLabel(item.fittingStart, zone)}` : null,
    !item.fittingStart && item.neededBy ? `Needed ${whenLabel(item.neededBy, zone)}` : null,
  ].filter(Boolean);

  return (
    <li
      className={`case-row${actions.selectedId === item.id ? ' selected' : ''}`}
      id={`case-${item.id}`}
    >
      <div className="case-main">
        <button type="button" className="case-title" onClick={() => actions.select(item.id)}>
          {item.appliance}
          {item.toothNumber ? ` · tooth ${item.toothNumber}` : ''}
        </button>
        <Link to={`/patients/${item.patientId}`} className="case-patient">
          {item.patientName}
        </Link>
        <span className={`stage-chip stage-${item.stage}`}>{stageLabel[item.stage]}</span>
        {inProgress(item.stage) && (
          <span
            className="progress"
            role="progressbar"
            aria-label={`${item.appliance} for ${item.patientName} progress`}
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={item.progress}
          >
            <span style={{ width: `${item.progress}%` }} />
          </span>
        )}
      </div>
      <p className="case-facts">{facts.join(' · ')}</p>
      {(item.attention ?? item.risk) && <p className="case-alert">{item.attention ?? item.risk}</p>}
      {item.risk && item.attention && item.risk !== item.attention && (
        <p className="case-alert">{item.risk}</p>
      )}
      <div className="case-actions">
        {item.stage === 'NeedsOrder' && (
          <button className="primary-button" type="button" onClick={() => actions.order(item)}>
            Order appliance
          </button>
        )}
        {item.stage === 'Waiting' && !item.inputReady && (
          <button
            className="primary-button"
            type="button"
            onClick={() => actions.confirmScan(item)}
          >
            Confirm scan received
          </button>
        )}
        {item.stage === 'Failed' && item.jobId && (
          <button className="primary-button" type="button" onClick={() => actions.reprint(item)}>
            Reprint
          </button>
        )}
        {item.next && mine && !item.next.blocked && (
          <button className="primary-button" type="button" onClick={() => actions.advance(item)}>
            {item.next.label}
          </button>
        )}
        {item.next?.blocked && (
          <span className="muted">
            {item.next.blocked}
            {item.next.blockedUntil ? ` (until ${clockLabel(item.next.blockedUntil, zone)})` : ''}
          </span>
        )}
        {item.next && !item.next.blocked && !mine && item.stage !== 'Ready' && (
          <span className="muted">
            Next: {item.next.label}
            {item.next.staffName
              ? ` (${item.next.staffName}${item.next.when ? `, ${whenLabel(item.next.when, zone)}` : ''})`
              : ''}
          </span>
        )}
      </div>
    </li>
  );
}
