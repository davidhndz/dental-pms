import { DateTime } from 'luxon';
import { clockLabel, stageLabel, whenLabel } from './production-labels';
import type { Board, BoardCase } from './production-api';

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
        <span className="swatch kind-finish" /> Wash and cure
        <span className="swatch done" /> Done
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
  const first = Math.max(0, Math.min(8, Math.floor(Math.min(...hoursOf, 8))));
  const last = Math.min(24, Math.max(18, Math.ceil(Math.max(...hoursOf, 18))));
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
          <div className="cal-track">
            {nowPct !== null && (
              <span className="cal-now" style={{ left: `${nowPct}%` }} aria-hidden="true" />
            )}
            {inDay[row].map((block, index) => {
              const owner = cases.get(block.caseId);
              const left = Math.max(0, pct(block.start));
              const right = Math.min(100, pct(block.end));
              const finished = DateTime.fromISO(block.end) <= now;
              const kind =
                block.kind === 'Print' ? 'print' : block.kind === 'Setup' ? 'setup' : 'finish';
              const text = `${block.label}. ${block.kind} ${clockLabel(block.start, zone)} to ${clockLabel(block.end, zone)}${owner ? `. ${stageLabel[owner.stage]}` : ''}`;
              return (
                <button
                  key={index}
                  type="button"
                  className={`cal-block kind-${kind}${finished ? ' done' : ''}${selectedId === block.caseId ? ' selected' : ''}`}
                  style={{ left: `${left}%`, width: `${Math.max(0.8, right - left)}%` }}
                  title={text}
                  aria-label={text}
                  onClick={() => select(block.caseId)}
                >
                  {block.kind === 'Print' ? block.label : ''}
                </button>
              );
            })}
          </div>
        </div>
      ))}
    </div>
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
