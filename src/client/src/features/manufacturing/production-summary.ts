import { DateTime } from 'luxon';
import type { BoardCase } from './production-api';
import { whenLabel } from './production-labels';

/** The one step a row's button does, or null when the next step isn't anyone's to press yet. */
export type StepKind = 'reprint' | 'design' | 'order' | 'confirmScan' | 'advance' | 'open';

export function nextStep(item: BoardCase): { kind: StepKind; label: string } | null {
  if (item.stage === 'Fitted') return null;
  if (item.stage === 'Failed') return item.jobId ? { kind: 'reprint', label: 'Reprint' } : null;
  if (item.design === 'Review') return { kind: 'design', label: 'Review design' };
  if (item.design === 'Designing') return null;
  if (item.stage === 'NeedsOrder') return { kind: 'order', label: 'Order' };
  if (item.stage === 'Waiting' && !item.inputReady)
    return { kind: 'confirmScan', label: 'Confirm scan' };
  if (item.next?.ready) return { kind: 'advance', label: item.next.label };
  return null;
}

/** When the patient needs the piece: the fitting if there is one, else the case's needed-by time. */
export function neededAt(item: BoardCase) {
  return item.fittingStart ?? item.neededBy;
}

const doneStages = new Set(['Ready', 'Fitted']);
const tightHours = 2;

/** Whether the piece will be ready in time: like a kitchen ticket, calm, then tight, then late. */
export function slack(item: BoardCase, now: DateTime): 'ok' | 'tight' | 'late' | null {
  const needed = neededAt(item);
  if (!needed || doneStages.has(item.stage)) return null;
  const neededTime = DateTime.fromISO(needed);
  if (neededTime < now) return 'late';
  if (item.readyAt) {
    const spare = neededTime.diff(DateTime.fromISO(item.readyAt), 'hours').hours;
    if (spare < 0) return 'late';
    if (spare < tightHours) return 'tight';
    return 'ok';
  }
  // Not planned yet: tight once the time left is short.
  return neededTime.diff(now, 'hours').hours < tightHours ? 'tight' : 'ok';
}

export type Tone = 'danger' | 'warning' | 'live' | 'done' | 'neutral';

/** The print has finished: the printer says 100%, or the unload step is ready or past due. */
const printDone = (item: BoardCase, now: DateTime) =>
  item.stage === 'Printing' &&
  ((item.telemetryPercent ?? 0) >= 100 ||
    (item.next?.action === 'release' &&
      (item.next.ready || (!!item.next.dueAt && DateTime.fromISO(item.next.dueAt) <= now))));

/** A short status for the row, and the tone it is drawn in. */
export function statusWord(
  item: BoardCase,
  zone: string,
  now: DateTime,
): { text: string; tone: Tone } {
  if (item.stage === 'Failed') return { text: 'Print failed', tone: 'danger' };
  if (item.design === 'Designing') return { text: 'Designing', tone: 'neutral' };
  if (item.design === 'Review') return { text: 'Approve design', tone: 'warning' };
  switch (item.stage) {
    case 'NeedsOrder':
      return { text: 'Needs order', tone: 'warning' };
    case 'Waiting':
      return item.inputReady
        ? { text: 'Waiting for a print time', tone: 'neutral' }
        : { text: 'Confirm scan', tone: 'warning' };
    case 'Scheduled':
      return {
        text: item.plannedStart ? `Starts ${whenLabel(item.plannedStart, zone, now)}` : 'Scheduled',
        tone: 'neutral',
      };
    case 'Printing':
      return printDone(item, now)
        ? { text: 'Done · unload', tone: 'warning' }
        : { text: `Printing ${Math.round(item.telemetryPercent ?? item.progress)}%`, tone: 'live' };
    case 'Finishing':
      return { text: 'Wash and cure', tone: 'live' };
    case 'Ready':
      return { text: 'Ready', tone: 'done' };
    default:
      return { text: 'Fitted', tone: 'done' };
  }
}

export const whenGroups = [
  { key: 'today', title: 'Today' },
  { key: 'tomorrow', title: 'Tomorrow' },
  { key: 'week', title: 'This week' },
  { key: 'later', title: 'Later' },
  { key: 'unscheduled', title: 'No date yet' },
  { key: 'fitted', title: 'Fitted' },
] as const;
export type WhenGroup = (typeof whenGroups)[number]['key'];

/** Which day group a row sits in. Anything overdue counts as today, so it stays in sight. */
export function whenGroup(item: BoardCase, zone: string, now: DateTime): WhenGroup {
  if (item.stage === 'Fitted') return 'fitted';
  const needed = neededAt(item);
  if (!needed) return 'unscheduled';
  const today = now.setZone(zone).startOf('day');
  const days = Math.floor(
    DateTime.fromISO(needed, { zone }).startOf('day').diff(today, 'days').days,
  );
  if (days <= 0) return 'today';
  if (days === 1) return 'tomorrow';
  if (days < 7) return 'week';
  return 'later';
}

type IssueKind = 'failed' | 'late' | 'unload' | 'scan' | 'design' | 'order' | 'stuck';
const issueOrder: IssueKind[] = ['failed', 'late', 'unload', 'scan', 'design', 'order', 'stuck'];

/** The one thing about this case a person has to deal with now, if any. */
export function issueOf(item: BoardCase, now: DateTime): IssueKind | null {
  if (item.stage === 'Fitted') return null;
  if (item.stage === 'Failed') return 'failed';
  if (slack(item, now) === 'late') return 'late';
  if (printDone(item, now)) return 'unload';
  if (item.stage === 'Waiting' && !item.inputReady) return 'scan';
  if (item.design === 'Review') return 'design';
  if (item.stage === 'NeedsOrder') return 'order';
  if (item.attention) return 'stuck';
  return null;
}

export type NeedsYouRow = {
  key: string;
  tone: 'danger' | 'warning';
  text: string;
  /** One case: its button does the step. Several: the button shows them in the list. */
  item?: BoardCase;
  ids: string[];
  button: string;
  step?: StepKind;
};

const who = (item: BoardCase) => `${item.appliance} for ${item.patientName}`;

function single(kind: IssueKind, item: BoardCase, zone: string, now: DateTime) {
  const needed = neededAt(item);
  switch (kind) {
    case 'failed':
      return {
        text: `${who(item)} failed${item.printer ? ` on ${item.printer}` : ''}${needed ? ` · needed ${whenLabel(needed, zone, now)}` : ''}`,
        button: 'Reprint',
        step: 'reprint' as const,
      };
    case 'late':
      return {
        text: `${who(item)} won't be ready by ${needed ? whenLabel(needed, zone, now) : 'the fitting'}`,
        button: 'Open',
        step: 'open' as const,
      };
    case 'unload':
      return {
        text: `${item.printer ?? 'A printer'} is done · unload ${who(item)}`,
        button: item.next?.label ?? 'Printer cleared',
        step: 'advance' as const,
      };
    case 'scan':
      return {
        text: `Confirm the scan for ${who(item)}${needed ? ` (needed ${whenLabel(needed, zone, now)})` : ''}`,
        button: 'Confirm scan',
        step: 'confirmScan' as const,
      };
    case 'design':
      return {
        text: `${who(item)}: design ready to approve`,
        button: 'Review design',
        step: 'design' as const,
      };
    case 'order':
      return { text: `${who(item)} needs ordering`, button: 'Order', step: 'order' as const };
    case 'stuck':
      return { text: `${who(item)}: ${item.attention}`, button: 'Open', step: 'open' as const };
  }
}

const groupText: Record<IssueKind, (n: number) => string> = {
  failed: (n) => `${n} prints failed`,
  late: (n) => `${n} appliances won't be ready in time`,
  unload: (n) => `${n} printers are done · unload and clear`,
  scan: (n) => `${n} scans need confirming`,
  design: (n) => `${n} designs are ready to approve`,
  order: (n) => `${n} appliances need ordering`,
  stuck: (n) => `${n} appliances need a look`,
};

/**
 * What needs a person now, most urgent first. Cases with the same problem share one row, so a busy morning is a
 * handful of lines rather than a wall of cards.
 */
export function needsYou(cases: BoardCase[], zone: string, now: DateTime): NeedsYouRow[] {
  const byKind = new Map<IssueKind, BoardCase[]>();
  for (const item of cases) {
    const kind = issueOf(item, now);
    if (kind) byKind.set(kind, [...(byKind.get(kind) ?? []), item]);
  }
  const soonest = (items: BoardCase[]) =>
    Math.min(...items.map((item) => Date.parse(neededAt(item) ?? '9999-12-31')));

  return issueOrder
    .filter((kind) => byKind.has(kind))
    .map((kind) => ({ kind, items: byKind.get(kind)! }))
    .sort(
      (a, b) =>
        Number(b.kind === 'failed' || b.kind === 'late') -
          Number(a.kind === 'failed' || a.kind === 'late') || soonest(a.items) - soonest(b.items),
    )
    .map(({ kind, items }) => {
      const tone = kind === 'failed' || kind === 'late' ? 'danger' : 'warning';
      const ids = items.map((item) => item.id);
      if (items.length === 1) {
        const item = items[0];
        return { key: `${kind}-${item.id}`, tone, item, ids, ...single(kind, item, zone, now) };
      }
      return { key: kind, tone, ids, text: groupText[kind](items.length), button: 'Show them' };
    });
}
