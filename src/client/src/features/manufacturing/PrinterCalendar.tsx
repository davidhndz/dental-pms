import { DateTime } from 'luxon';
import { useEffect, useRef, useState, type PointerEvent as ReactPointerEvent } from 'react';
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
  // The day timeline scrolls across three days, so the heading and the arrows follow the day in view.
  const [visible, setVisible] = useState(day);
  const [jump, setJump] = useState(0);
  const shown = view === 'day' ? visible : day;
  const move = (days: number) => {
    setDay(DateTime.fromISO(shown, { zone }).plus({ days }).toISODate() ?? day);
    setJump((value) => value + 1);
  };
  const cases = new Map(board.cases.map((item) => [item.id, item]));
  const heading =
    view === 'day'
      ? DateTime.fromISO(shown, { zone }).toFormat('cccc, LLLL d')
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
          <button
            className="secondary-button"
            type="button"
            onClick={() => {
              setDay(today);
              setJump((value) => value + 1);
            }}
          >
            {view === 'day' ? 'Now' : 'Today'}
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
      {view === 'day' ? (
        <DayLanes
          board={board}
          zone={zone}
          day={day}
          jump={jump}
          onVisibleDay={setVisible}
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
        <span className="swatch live" /> Printing <span className="swatch planned" /> Planned{' '}
        <span className="swatch hand" /> Needs a hand <span className="swatch failed" /> Failed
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

const HOUR_PX = 96;
const WINDOW_HOURS = 72;

function DayLanes({
  board,
  zone,
  day,
  jump,
  onVisibleDay,
  cases,
  selectedId,
  select,
  clear,
}: LaneProps & { jump: number; onVisibleDay: (day: string) => void }) {
  // Yesterday, the chosen day and tomorrow on one strip you can scroll or drag through.
  const rangeStart = DateTime.fromISO(day, { zone }).startOf('day').minus({ days: 1 });
  const rangeEnd = rangeStart.plus({ hours: WINDOW_HOURS });
  const inDay = board.printers.map((printer) =>
    printer.blocks.filter(
      (block) =>
        DateTime.fromISO(block.start) < rangeEnd && DateTime.fromISO(block.end) > rangeStart,
    ),
  );
  const span = WINDOW_HOURS * 60;
  const pct = (instant: string) =>
    (DateTime.fromISO(instant).diff(rangeStart, 'minutes').minutes / span) * 100;
  const now = DateTime.fromISO(board.now);
  const nowPct = now >= rangeStart && now <= rangeEnd ? pct(board.now) : null;
  const width = WINDOW_HOURS * HOUR_PX;

  const scroller = useRef<HTMLDivElement>(null);
  const nameWidth = () =>
    scroller.current?.querySelector<HTMLElement>('.cal-lane .cal-name')?.offsetWidth ?? 0;
  // Open on now (two hours back) for today, or 7 am on another day; again whenever Now or an arrow is pressed.
  useEffect(() => {
    const box = scroller.current;
    if (!box) return;
    const dayStart = rangeStart.plus({ days: 1 });
    const target =
      nowPct !== null && now >= dayStart && now < dayStart.plus({ days: 1 })
        ? now.minus({ hours: 2 })
        : dayStart.plus({ hours: 7 });
    box.scrollLeft = (target.diff(rangeStart, 'minutes').minutes / span) * width;
    // Only when the day or a jump changes, not on every board refresh.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [day, jump]);
  const onScroll = () => {
    const box = scroller.current;
    if (!box) return;
    const middle = box.scrollLeft + (box.clientWidth - nameWidth()) / 2;
    const at = rangeStart.plus({ minutes: (middle / width) * span });
    onVisibleDay(at.toISODate() ?? day);
  };
  useEffect(onScroll);

  // Drag the empty timeline to scroll, like a map. Clicks on blocks still open them.
  const drag = useRef<{ x: number; left: number } | null>(null);
  const down = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (event.button !== 0 || (event.target as HTMLElement).closest('button')) return;
    drag.current = { x: event.clientX, left: scroller.current?.scrollLeft ?? 0 };
    scroller.current?.setPointerCapture(event.pointerId);
  };
  const moveDrag = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (!drag.current || !scroller.current) return;
    scroller.current.scrollLeft = drag.current.left - (event.clientX - drag.current.x);
  };
  const up = () => {
    drag.current = null;
  };

  return (
    <div
      className="cal-scroll"
      ref={scroller}
      onScroll={onScroll}
      onPointerDown={down}
      onPointerMove={moveDrag}
      onPointerUp={up}
      onPointerCancel={up}
      style={{ ['--hour' as string]: `${HOUR_PX}px`, ['--track' as string]: `${width}px` }}
    >
      <div className="cal-day" role="list" aria-label="Printers">
        <div className="cal-axis" aria-hidden="true">
          <span className="cal-name" />
          <div className="cal-track">
            {Array.from({ length: WINDOW_HOURS }, (_, index) => {
              const hour = rangeStart.plus({ hours: index });
              return (
                <span
                  key={index}
                  className={hour.hour === 0 ? 'cal-midnight' : undefined}
                  style={{ left: `${(index / WINDOW_HOURS) * 100}%` }}
                >
                  {hour.hour === 0
                    ? hour.toFormat('ccc LLL d')
                    : hour.toFormat('h a').toLowerCase()}
                </span>
              );
            })}
          </div>
        </div>
        {board.printers.map((printer, row) => (
          <div className="cal-lane" key={printer.id} role="listitem">
            <span className="cal-name">
              <span className={`printer-dot state-${printer.state ?? 'Idle'}`} aria-hidden="true" />
              {printer.name}
              {(() => {
                const status = laneStatus(printer, board, zone);
                return <small className={`lane-status tone-${status.tone}`}>{status.text}</small>;
              })()}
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
        // Four states only: printing, planned, needs a hand (done but not unloaded, or late to start), failed.
        const failed = owner?.stage === 'Failed';
        const hand =
          !failed &&
          ((owner?.next?.action === 'release' && owner.next.ready && block.kind === 'Print') ||
            (DateTime.fromISO(block.start) < now &&
              !finished &&
              owner?.stage === 'Scheduled' &&
              block.kind !== 'Wash and cure'));
        const text = `${block.label}. ${block.kind} ${clockLabel(block.start, zone)} to ${clockLabel(block.end, zone)}${owner ? `. ${stageLabel[owner.stage]}` : ''}`;
        const title = owner?.appliance ?? block.label;
        return (
          <button
            key={block.caseId + block.kind + block.start}
            type="button"
            className={`cal-block kind-${kind}${finished && !hand && !failed ? ' done' : ''}${live && !hand ? ' live' : ''}${hand ? ' hand' : ''}${failed ? ' failed' : ''}${selectedId === block.caseId ? ' selected' : ''}`}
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

/** One line under a printer's name: what it is doing and how long is left. */
function laneStatus(printer: Board['printers'][number], board: Board, zone: string) {
  const now = DateTime.fromISO(board.now);
  const state = printer.state ?? 'Idle';
  if (state === 'Fault' || printer.holding) return { text: 'Failed', tone: 'danger' };
  const current = board.cases.find(
    (item) => item.stage === 'Printing' && item.printer === printer.name,
  );
  if (current) {
    if (state === 'Finished' || (current.next?.action === 'release' && current.next.ready))
      return { text: 'Done · unload', tone: 'warning' };
    const left = current.readyAt
      ? DateTime.fromISO(current.readyAt).diff(now, ['hours', 'minutes'])
      : null;
    const text =
      left && left.as('minutes') > 0
        ? `Printing · ${left.hours ? `${left.hours} h ` : ''}${Math.round(left.minutes)} m left`
        : 'Printing';
    return { text, tone: 'live' };
  }
  if (!printer.active) return { text: 'Off', tone: 'neutral' };
  const next = printer.blocks
    .filter((block) => block.kind === 'Print' && DateTime.fromISO(block.start) > now)
    .sort((x, y) => x.start.localeCompare(y.start))[0];
  return {
    text: next ? `Idle · next ${clockLabel(next.start, zone)}` : 'Idle',
    tone: 'neutral',
  };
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
