import { useQuery } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { useState } from 'react';
import { useSearchParams } from 'react-router';
import type { StaffSession } from '../auth/staff-session';
import { reprintJob } from '../orders/order-api';
import { ProposalList } from '../agents/ProposalCard';
import { CaseDrawer } from './CaseDrawer';
import { CaseKanban } from './CaseKanban';
import { CaseList, matches, sectionOf, type CaseFilter } from './CaseList';
import { PrinterCalendar, weekStart, type CalendarView } from './PrinterCalendar';
import { ReplanNow } from './ReplanNow';
import { ScheduleWaiting } from './ScheduleWaiting';
import {
  loadBoard,
  productionKey,
  productionPost,
  type BoardCase,
  type JobRow,
  type ProductionSetup,
  type Requirement,
} from './production-api';
import { clockLabel } from './production-labels';
import { RequirementForm } from './ProductionPage';
import type { Submit } from './production-form';

export function ProductionBoard({
  session,
  setup,
  jobs,
  requirements,
  run,
}: {
  session: StaffSession;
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
}) {
  const zone = setup.timezone;
  const admin = session.roles.includes('Administrator');
  const [day, setDay] = useState(() => DateTime.now().setZone(zone).toISODate() ?? '');
  const [view, setView] = useState<CalendarView>('day');
  const [filter, setFilter] = useState<CaseFilter>(null);
  const [params] = useSearchParams();
  const [selectedId, setSelectedId] = useState<string | undefined>(
    () => params.get('case') ?? undefined,
  );
  const [ordering, setOrdering] = useState(false);
  const [layout, setLayout] = useState<'board' | 'list'>('board');

  const first =
    view === 'week' ? weekStart(day, zone) : DateTime.fromISO(day, { zone }).startOf('day');
  const from = first.toUTC().toISO({ suppressMilliseconds: true }) ?? '';
  const to =
    first
      .plus({ days: view === 'week' ? 7 : 1 })
      .toUTC()
      .toISO({ suppressMilliseconds: true }) ?? '';
  const board = useQuery({
    queryKey: [...productionKey, 'board', from, to],
    queryFn: ({ signal }) => loadBoard(from, to, signal),
    enabled: !!from && !!to,
    refetchInterval: 30_000,
    placeholderData: (previous) => previous,
  });

  if (board.isPending) return <p role="status">Loading production…</p>;
  if (board.isError) return <p role="alert">Unable to load production.</p>;

  const cases = board.data.cases;
  const selected = cases.find((item) => item.id === selectedId);
  const count = (test: (item: BoardCase) => boolean) => cases.filter(test).length;
  const chips: { key: Exclude<CaseFilter, null>; label: string; value: number }[] = [
    {
      key: 'attention',
      label: 'Needs attention',
      value: count((item) => sectionOf(item) === 'attention'),
    },
    { key: 'order', label: 'Needs an order', value: count((item) => item.stage === 'NeedsOrder') },
    {
      key: 'waiting',
      label: 'Waiting or scheduled',
      value: count((item) => item.stage === 'Waiting' || item.stage === 'Scheduled'),
    },
    {
      key: 'printing',
      label: 'In production',
      value: count((item) => ['Printing', 'Finishing'].includes(item.stage)),
    },
    { key: 'ready', label: 'Ready for fitting', value: count((item) => item.stage === 'Ready') },
  ];

  function select(id: string, order = false) {
    setSelectedId(id);
    setOrdering(order);
    document.getElementById(`case-${id}`)?.scrollIntoView({ block: 'nearest' });
  }

  const actions = {
    zone,
    actor: session.staffId,
    selectedId,
    select: (id: string) => select(id),
    order: (item: BoardCase) => select(item.id, true),
    advance: (item: BoardCase) => {
      const due = item.next?.dueAt;
      // Clearing the printer is normally done once the print should be finished.
      if (
        item.next?.action === 'release' &&
        due &&
        new Date(due) > new Date() &&
        !window.confirm(
          `The print is not due to finish until ${clockLabel(due, zone)}. Confirm it is unloaded and the printer is cleared anyway?`,
        )
      )
        return;
      if (item.jobId && item.next)
        run(() =>
          productionPost(`jobs/${item.jobId}/${item.next!.action}`, {
            version: item.jobVersion,
            reason: '',
          }),
        );
    },
    confirmScan: (item: BoardCase) => {
      if (item.requirementId && item.requirementVersion)
        run(() =>
          productionPost(`requirements/${item.requirementId}/confirm-input`, {
            version: item.requirementVersion,
          }),
        );
    },
    // A design is approved only after looking at it, so this opens the case with the design and its approval.
    approveDesign: (item: BoardCase) => select(item.id),
    reprint: (item: BoardCase) => {
      if (item.jobId && item.jobVersion) run(() => reprintJob(item.jobId!, item.jobVersion!));
    },
  };

  return (
    <div className={`production-board${selected ? ' has-drawer' : ''}`}>
      <ProposalList kind="ProductionRecovery" showPatient />
      <div className="board-toolbar">
        <div className="board-chips" role="group" aria-label="Filter appliances">
          {chips.map((chip) => (
            <button
              key={chip.key}
              type="button"
              aria-pressed={filter === chip.key}
              className={`board-chip${filter === chip.key ? ' selected' : ''}${chip.key === 'attention' && chip.value ? ' alert' : ''}`}
              onClick={() => setFilter(filter === chip.key ? null : chip.key)}
            >
              <strong>{chip.value}</strong> {chip.label}
            </button>
          ))}
        </div>
        <div className="board-actions">
          {board.data?.utilisation && (
            <span className="printer-load" role="status">
              <span className="load-bar" aria-hidden="true">
                <i
                  style={{
                    width: `${(100 * board.data.utilisation.busy) / Math.max(1, board.data.utilisation.total)}%`,
                  }}
                />
              </span>
              <strong>
                {board.data.utilisation.busy} of {board.data.utilisation.total}
              </strong>{' '}
              printers busy
            </span>
          )}
          <ReplanNow />
        </div>
      </div>
      <ScheduleWaiting
        waiting={count((item) => item.stage === 'Waiting' && item.inputReady)}
        cases={cases}
      />
      <PrinterCalendar
        board={board.data}
        zone={zone}
        day={day}
        view={view}
        setDay={setDay}
        setView={setView}
        selectedId={selectedId}
        select={(id) => select(id)}
        clear={(jobId, version) =>
          run(() => productionPost(`jobs/${jobId}/release`, { version, reason: '' }))
        }
      />
      <div className="layout-toggle" role="group" aria-label="Appliance layout">
        <button
          type="button"
          aria-pressed={layout === 'board'}
          className={layout === 'board' ? 'selected' : ''}
          onClick={() => setLayout('board')}
        >
          Columns
        </button>
        <button
          type="button"
          aria-pressed={layout === 'list'}
          className={layout === 'list' ? 'selected' : ''}
          onClick={() => setLayout('list')}
        >
          List
        </button>
      </div>
      {layout === 'board' ? (
        <CaseKanban cases={cases.filter((item) => matches(item, filter))} actions={actions} />
      ) : (
        <CaseList cases={cases.filter((item) => matches(item, filter))} actions={actions} />
      )}
      {admin && (
        <details className="panel">
          <summary>Advanced: create a fabrication requirement manually</summary>
          <RequirementForm zone={zone} submit={run} />
        </details>
      )}
      {selected && (
        <CaseDrawer
          item={selected}
          zone={zone}
          actor={session.staffId}
          admin={admin}
          setup={setup}
          jobs={jobs}
          requirements={requirements}
          run={run}
          close={() => setSelectedId(undefined)}
          ordering={ordering}
        />
      )}
    </div>
  );
}
