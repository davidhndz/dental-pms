import { DateTime } from 'luxon';
import { clockLabel, stageLabel, whenLabel } from './production-labels';
import type { Board, BoardCase } from './production-api';
import { packRows } from './calendar-layout';

export type CalendarView = 'day' | 'week';

export function PrinterCalendar({
  board,
  zone,
  day,
  view,
  setDay,
  setView,
  selectedId,
  select,
  clear,
}: {
  board: Board;
  zone: string;
  day: string;
  view: CalendarView;
  setDay: (day: string) => void;
  setView: (view: CalendarView) => void;
  selectedId: string | undefined;
  select: (id: string) => void;
  clear: (jobId: string, version: string) => void;
}) {
  const today = DateTime.now().setZone(zone).toISODate() ?? day;
  const step = view === 'week' ? 7 : 1;
  const move = (days: number) =>
    setDay(DateTime.fromISO(day, { zone }).plus({ days }).toISODate() ?? day);
  const cases = new Map(board.cases.map((item) => [item.id, item]));
  const heading =
    view === 'day'
      ? DateTime.fromISO(day, { zone }).toFormat('cccc, LLLL d')
      : `Week of ${weekStart(day, zone).toFormat('LLLL d')}`;

  return (
    <section className="panel printer-calendar" aria-label="Printer calendar">
      <div className="calendar-toolbar">
        <h2>{heading}</h2>
        <div className="inline-actions">
          <button
            className="secondary-button"
            type="button"
            onClick={() => move(-step)}
            aria-label="Previous"
          >
            ‹
          </button>
          <button className="secondary-button" type="button" onClick={() => setDay(today)}>
            Today
          </button>
          <button
            className="secondary-button"
            type="button"
            onClick={() => move(step)}
            aria-label="Next"
          >
            ›
          </button>
          <span className="segmented" role="group" aria-label="Calendar range">
            {(['day', 'week'] as const).map((option) => (
              <button
                key={option}
                type="button"
                aria-pressed={view === option}
                className={view === option ? 'selected' : ''}
                onClick={() => setView(option)}
              >
                {option === 'day' ? 'Day' : 'Week'}
              </button>
            ))}
          </span>
        </div>
      </div>
      {board.printers.length === 0 && <p>No printers are set up yet.</p>}
      <OnThePrinters board={board} zone={zone} cases={cases} select={select} />
      {view === 'day' ? (
        <DayLanes
          board={board}
          zone={zone}
          day={day}
          cases={cases}
          selectedId={selectedId}
          select={select}
          clear={clear}
        />
      ) : (
        <WeekRows
          board={board}
          zone={zone}
          day={day}
          cases={cases}
          selectedId={selectedId}
          select={select}
          clear={clear}
        />
      )}
      <p className="calendar-legend" aria-hidden="true">
        <span className="swatch kind-setup" /> Setup <span className="swatch kind-print" /> Printing{' '}
        <span className="swatch kind-finish" /> Wash and cure <span className="swatch done" /> Done{' '}
        <span className="swatch live" /> Printing now
      </p>
    </section>
  );
}

export const weekStart = (day: string, zone: string) =>
  DateTime.fromISO(day, { zone }).startOf('week');

type LaneProps = {
  board: Board;
  zone: string;
  day: string;
  cases: Map<string, BoardCase>;
  selectedId: string | undefined;
  select: (id: string) => void;
  clear: (jobId: string, version: string) => void;
};

function DayLanes({ board, zone, day, cases, selectedId, select, clear }: LaneProps) {
  const start = DateTime.fromISO(day, { zone }).startOf('day');
  const end = start.plus({ days: 1 });
  const inDay = board.printers.map((printer) =>
    printer.blocks.filter(
      (block) => DateTime.fromISO(block.start) < end && DateTime.fromISO(block.end) > start,
    ),
  );
  const hoursOf = inDay
    .flat()
    .flatMap((block) => [
      DateTime.fromISO(block.start).diff(start, 'hours').hours,
      DateTime.fromISO(block.end).diff(start, 'hours').hours,
    ]);
  const nowHour = DateTime.fromISO(board.now).diff(start, 'hours').hours;
  const isToday = nowHour >= 0 && nowHour < 24;
  // Today shows a 10 hour window around now, so blocks stay wide enough to read; other days show working hours.
  const first = isToday
    ? Math.max(0, Math.min(12, Math.floor(nowHour) - 2))
    : Math.max(0, Math.min(8, Math.floor(Math.min(...hoursOf, 8))));
  const last = isToday
    ? first + 10
    : Math.min(24, Math.max(18, Math.ceil(Math.max(...hoursOf, 18))));
  const rangeStart = start.plus({ hours: first });
  const span = (last - first) * 60;
  const pct = (instant: string) =>
    (DateTime.fromISO(instant).diff(rangeStart, 'minutes').minutes / span) * 100;
  const now = DateTime.fromISO(board.now);
  const nowPct =
    now >= rangeStart && now <= rangeStart.plus({ minutes: span }) ? pct(board.now) : null;

  return (
    <div className="cal-day" role="list" aria-label="Printers">
      <div className="cal-axis" aria-hidden="true">
        <span className="cal-name" />
        <div className="cal-track">
          {Array.from({ length: last - first }, (_, index) => (
            <span key={index} style={{ left: `${(index / (last - first)) * 100}%` }}>
              {rangeStart.plus({ hours: index }).toFormat('h a').toLowerCase()}
            </span>
          ))}
        </div>
      </div>
      {board.printers.map((printer, row) => (
        <div className="cal-lane" key={printer.id} role="listitem">
          <span className="cal-name">
            <span className={`printer-dot state-${printer.state ?? 'Idle'}`} aria-hidden="true" />
            {printer.name}
            {printer.holding &&
              (printer.holding.canClear ? (
                <button
                  className="secondary-button lane-clear"
                  type="button"
                  title={`${printer.holding.label} failed and is still on this printer`}
                  onClick={() => clear(printer.holding!.jobId, printer.holding!.version)}
                >
                  Clear failed print
                </button>
              ) : (
                <span className="muted lane-clear">Failed print waiting to be cleared</span>
              ))}
            {printer.tankCapacityMl ? (
              <span
                className={`resin-gauge${printer.tankMl! / printer.tankCapacityMl < 0.2 ? ' low' : ''}`}
                role="img"
                aria-label={`${printer.resinName ?? 'Resin'} tank ${Math.round(printer.tankMl ?? 0)} of ${Math.round(printer.tankCapacityMl)} millilitres, printer ${(printer.state ?? 'Idle').toLowerCase()}`}
                title={`${printer.resinName ?? 'Resin'}: ${Math.round(printer.tankMl ?? 0)} mL left · ${printer.state ?? 'Idle'}`}
              >
                <span
                  style={{
                    width: `${Math.min(100, ((printer.tankMl ?? 0) / printer.tankCapacityMl) * 100)}%`,
                  }}
                />
              </span>
            ) : null}
          </span>
          <Track
            blocks={inDay[row].filter((block) => block.kind !== 'Wash and cure')}
            nowPct={nowPct}
            now={now}
            pct={pct}
            cases={cases}
            zone={zone}
            selectedId={selectedId}
            select={select}
          />
        </div>
      ))}
      <div className="cal-lane cal-wash" role="listitem">
        <span className="cal-name">Wash and cure</span>
        <Track
          blocks={inDay.flat().filter((block) => block.kind === 'Wash and cure')}
          nowPct={nowPct}
          now={now}
          pct={pct}
          cases={cases}
          zone={zone}
          selectedId={selectedId}
          select={select}
        />
      </div>
    </div>
  );
}

type Block = Board['printers'][number]['blocks'][number];

/** One row of the timeline. Blocks that would overlap are stacked, so nothing covers anything else. */
function Track({
  blocks,
  nowPct,
  now,
  pct,
  cases,
  zone,
  selectedId,
  select,
}: {
  blocks: Block[];
  nowPct: number | null;
  now: DateTime;
  pct: (instant: string) => number;
  cases: Map<string, BoardCase>;
  zone: string;
  selectedId: string | undefined;
  select: (id: string) => void;
}) {
  const placed = packRows(
    blocks.map((block) => ({
      block,
      start: DateTime.fromISO(block.start).toMillis(),
      end: DateTime.fromISO(block.end).toMillis(),
    })),
  );
  const rows = Math.max(1, ...placed.map((entry) => entry.row + 1));
  return (
    <div className="cal-track" style={{ height: `${rows * 3.3 + 0.3}rem` }}>
      {nowPct !== null && (
        <span className="cal-now" style={{ left: `${nowPct}%` }} aria-hidden="true" />
      )}
      {placed.map(({ item: { block }, row }) => {
        const owner = cases.get(block.caseId);
        const left = Math.max(0, pct(block.start));
        const right = Math.min(100, pct(block.end));
        const finished = DateTime.fromISO(block.end) <= now;
        const live = block.kind === 'Print' && owner?.stage === 'Printing' && !finished;
        const kind = block.kind === 'Print' ? 'print' : block.kind === 'Setup' ? 'setup' : 'finish';
        const text = `${block.label}. ${block.kind} ${clockLabel(block.start, zone)} to ${clockLabel(block.end, zone)}${owner ? `. ${stageLabel[owner.stage]}` : ''}`;
        const title = owner?.appliance ?? block.label;
        return (
          <button
            key={block.caseId + block.kind + block.start}
            type="button"
            className={`cal-block kind-${kind}${finished ? ' done' : ''}${live ? ' live' : ''}${selectedId === block.caseId ? ' selected' : ''}`}
            style={{
              left: `${left}%`,
              width: `${Math.max(0.8, right - left)}%`,
              top: `${row * 3.3 + 0.2}rem`,
            }}
            title={text}
            aria-label={text}
            onClick={() => select(block.caseId)}
          >
            {live && owner?.telemetryPercent != null && (
              <span
                className="cal-fill"
                style={{ width: `${owner.telemetryPercent}%` }}
                aria-hidden="true"
              />
            )}
            {block.kind !== 'Setup' && (
              <span className="cal-text">
                <strong>{title}</strong>
                <span>{owner?.patientName ?? ''}</span>
              </span>
            )}
          </button>
        );
      })}
    </div>
  );
}

/** What each printer is doing right now, and who it is for. */
function OnThePrinters({
  board,
  zone,
  cases,
  select,
}: {
  board: Board;
  zone: string;
  cases: Map<string, BoardCase>;
  select: (id: string) => void;
}) {
  const now = DateTime.fromISO(board.now);
  return (
    <section aria-label="On the printers now">
      <h3 className="on-printers-title">On the printers now</h3>
      <ul className="on-printers">
        {board.printers
          .filter((printer) => printer.active)
          .map((printer) => {
            const current = board.cases.find(
              (item) => item.stage === 'Printing' && item.printer === printer.name,
            );
            const next = printer.blocks
              .filter((block) => block.kind === 'Print' && DateTime.fromISO(block.start) > now)
              .sort((a, b) => a.start.localeCompare(b.start))[0];
            const upcoming = next ? cases.get(next.caseId) : undefined;
            const state = printer.state ?? 'Idle';
            return (
              <li key={printer.id}>
                <button
                  type="button"
                  className={`on-printer state-${state}${current ? ' busy' : ''}`}
                  disabled={!current && !upcoming}
                  onClick={() => select((current ?? upcoming)!.id)}
                >
                  <span className="on-printer-name">
                    <span className={`printer-dot state-${state}`} aria-hidden="true" />
                    {printer.name}
                  </span>
                  {current ? (
                    <>
                      <strong>{current.appliance}</strong>
                      <span>{current.patientName}</span>
                      <span className="muted">
                        {state === 'Finished'
                          ? 'Printed · waiting to unload'
                          : `${current.telemetryPercent != null ? `${current.telemetryPercent}% · ` : ''}${
                              current.readyAt
                                ? `ready ${clockLabel(current.readyAt, zone)}`
                                : 'printing'
                            }`}
                      </span>
                    </>
                  ) : (
                    <>
                      <strong className={state === 'Fault' ? undefined : 'muted'}>
                        {state === 'Fault' ? 'Print failed' : 'Idle'}
                      </strong>
                      <span className="muted">
                        {state === 'Fault'
                          ? `${printer.holding?.label ?? 'A failed print'} is still on the plate. Clear it to print again.`
                          : upcoming && next
                            ? `Next: ${upcoming.appliance}, ${upcoming.patientName} at ${clockLabel(next.start, zone)}`
                            : 'Nothing planned'}
                      </span>
                    </>
                  )}
                </button>
              </li>
            );
          })}
      </ul>
    </section>
  );
}

function WeekRows({ board, zone, day, cases, selectedId, select }: LaneProps) {
  const first = weekStart(day, zone);
  const days = Array.from({ length: 7 }, (_, index) => first.plus({ days: index }));
  return (
    <div className="cal-week" role="table" aria-label="Printers by day">
      <div className="cal-week-row cal-week-head" role="row">
        <span role="columnheader" />
        {days.map((date) => (
          <span
            key={date.toISODate()}
            role="columnheader"
            className={date.hasSame(DateTime.now().setZone(zone), 'day') ? 'today' : ''}
          >
            {date.toFormat('ccc d')}
          </span>
        ))}
      </div>
      {board.printers.map((printer) => (
        <div className="cal-week-row" role="row" key={printer.id}>
          <span className="cal-name" role="rowheader">
            {printer.name}
          </span>
          {days.map((date) => {
            const prints = printer.blocks
              .filter(
                (block) =>
                  block.kind === 'Print' &&
                  DateTime.fromISO(block.start, { zone }).hasSame(date, 'day'),
              )
              .sort((a, b) => a.start.localeCompare(b.start));
            return (
              <div role="cell" key={date.toISODate()} className="cal-week-cell">
                {prints.map((block) => (
                  <button
                    key={block.caseId + block.start}
                    type="button"
                    className={`cal-chip stage-${cases.get(block.caseId)?.stage ?? 'Scheduled'}${selectedId === block.caseId ? ' selected' : ''}`}
                    title={`${block.label}, ${whenLabel(block.start, zone)}`}
                    onClick={() => select(block.caseId)}
                  >
                    {clockLabel(block.start, zone)} {block.label}
                  </button>
                ))}
              </div>
            );
          })}
        </div>
      ))}
    </div>
  );
}
