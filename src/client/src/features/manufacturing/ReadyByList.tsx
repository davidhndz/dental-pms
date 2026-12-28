import { DateTime } from 'luxon';
import { useState } from 'react';
import { Link } from 'react-router';
import { toothLabel } from '../imaging/teeth';
import type { BoardCase } from './production-api';
import { clockLabel, whenLabel } from './production-labels';
import {
  issueOf,
  neededAt,
  nextStep,
  slack,
  statusWord,
  whenGroup,
  whenGroups,
  type StepKind,
} from './production-summary';

export type ListFilter = { label: string; ids: string[] } | null;

/**
 * Every appliance once, sorted by when the patient needs it. Like a departures board: when, what, where, and one
 * word of status, with the needed time turning amber, then red, as it gets tight.
 */
export function ReadyByList({
  cases,
  zone,
  now,
  selectedId,
  select,
  doStep,
  filter,
  clearFilter,
}: {
  cases: BoardCase[];
  zone: string;
  now: DateTime;
  selectedId: string | undefined;
  select: (id: string) => void;
  doStep: (kind: StepKind, item: BoardCase) => void;
  filter: ListFilter;
  clearFilter: () => void;
}) {
  const [search, setSearch] = useState('');
  const [onlyNeeds, setOnlyNeeds] = useState(false);
  const [showFitted, setShowFitted] = useState(false);
  const words = search.trim().toLowerCase();
  const visible = cases.filter(
    (item) =>
      (!filter || filter.ids.includes(item.id)) &&
      (!onlyNeeds || issueOf(item, now)) &&
      (showFitted || item.stage !== 'Fitted' || filter?.ids.includes(item.id)) &&
      (!words || `${item.appliance} ${item.patientName}`.toLowerCase().includes(words)),
  );
  const fitted = cases.filter((item) => item.stage === 'Fitted').length;
  const time = (item: BoardCase) => Date.parse(neededAt(item) ?? item.plannedStart ?? '9999-12-31');

  return (
    <section className="ready-by" aria-label="Appliances by when they're needed">
      <div className="ready-tools">
        <h2>Appliances</h2>
        <input
          type="search"
          aria-label="Find an appliance or patient"
          placeholder="Find a patient or appliance"
          value={search}
          onChange={(event) => setSearch(event.target.value)}
        />
        <label className="check">
          <input
            type="checkbox"
            checked={onlyNeeds}
            onChange={(event) => setOnlyNeeds(event.target.checked)}
          />
          Only what needs you
        </label>
        {fitted > 0 && (
          <label className="check">
            <input
              type="checkbox"
              checked={showFitted}
              onChange={(event) => setShowFitted(event.target.checked)}
            />
            Show fitted ({fitted})
          </label>
        )}
      </div>
      {filter && (
        <p className="ready-filter">
          Showing: {filter.label}{' '}
          <button type="button" className="text-button" onClick={clearFilter}>
            Show all
          </button>
        </p>
      )}
      {whenGroups.map((group) => {
        const rows = visible
          .filter((item) => whenGroup(item, zone, now) === group.key)
          .sort((a, b) => time(a) - time(b));
        if (!rows.length) return null;
        return (
          <section key={group.key} className="ready-group" aria-label={group.title}>
            <h3>
              {group.title} <span className="count">{rows.length}</span>
            </h3>
            <ul>
              {rows.map((item) => (
                <ReadyRow
                  key={item.id}
                  item={item}
                  zone={zone}
                  now={now}
                  today={group.key === 'today'}
                  selected={selectedId === item.id}
                  select={select}
                  doStep={doStep}
                />
              ))}
            </ul>
          </section>
        );
      })}
      {visible.length === 0 && <p className="muted">No appliances match.</p>}
    </section>
  );
}

function ReadyRow({
  item,
  zone,
  now,
  today,
  selected,
  select,
  doStep,
}: {
  item: BoardCase;
  zone: string;
  now: DateTime;
  today: boolean;
  selected: boolean;
  select: (id: string) => void;
  doStep: (kind: StepKind, item: BoardCase) => void;
}) {
  const needed = neededAt(item);
  const status = statusWord(item, zone, now);
  const step = nextStep(item);
  // Under Today, a time from today is just the clock; anything overdue from an earlier day keeps its date.
  const time = (instant: string) =>
    today && DateTime.fromISO(instant, { zone }).hasSame(now.setZone(zone), 'day')
      ? clockLabel(instant, zone)
      : whenLabel(instant, zone, now);
  const showReady = item.readyAt && !['Ready', 'Fitted'].includes(item.stage);

  return (
    <li id={`case-${item.id}`} className={`ready-row${selected ? ' selected' : ''}`}>
      <span className={`ready-when slack-${slack(item, now) ?? 'none'}`}>
        {needed ? time(needed) : '—'}
        {showReady && <small>ready {time(item.readyAt!)}</small>}
      </span>
      <span className="ready-what">
        <button type="button" className="case-title" onClick={() => select(item.id)}>
          {item.appliance}
          {item.toothNumber ? ` · tooth ${toothLabel(item.toothNumber)}` : ''}
        </button>
        <Link to={`/patients/${item.patientId}`} className="case-patient">
          {item.patientName}
        </Link>
      </span>
      <span className="ready-printer">{item.printer ?? 'Not planned'}</span>
      <span className={`ready-status tone-${status.tone}`}>
        {status.text}
        {status.tone === 'live' && item.stage === 'Printing' && (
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
      </span>
      <span className="ready-action">
        {step && (
          <button
            type="button"
            className={status.tone === 'danger' ? 'primary-button' : 'secondary-button'}
            onClick={() => doStep(step.kind, item)}
          >
            {step.label}
            <span className="visually-hidden">
              {' '}
              for {item.appliance}, {item.patientName}
            </span>
          </button>
        )}
      </span>
    </li>
  );
}
