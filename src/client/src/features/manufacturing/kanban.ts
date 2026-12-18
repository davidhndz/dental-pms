import type { BoardCase } from './production-api';

export type ColumnKey =
  'design' | 'approve' | 'order' | 'scheduled' | 'printing' | 'finishing' | 'ready';

export const columns: { key: ColumnKey; title: string }[] = [
  { key: 'design', title: 'Design and plan' },
  { key: 'approve', title: 'Approve design' },
  { key: 'order', title: 'Needs order or waiting' },
  { key: 'scheduled', title: 'Scheduled' },
  { key: 'printing', title: 'Printing' },
  { key: 'finishing', title: 'Wash and cure' },
  { key: 'ready', title: 'Ready for fitting' },
];

/** The column where the appliance's work currently sits, ignoring the design step. */
function stageColumn(item: BoardCase): ColumnKey | 'fitted' | 'failed' {
  switch (item.stage) {
    case 'NeedsOrder':
    case 'Waiting':
      return 'order';
    case 'Scheduled':
      return 'scheduled';
    case 'Printing':
      return 'printing';
    case 'Finishing':
      return 'finishing';
    case 'Ready':
      return 'ready';
    case 'Fitted':
      return 'fitted';
    case 'Failed':
      return 'failed';
  }
}

export function columnOf(item: BoardCase): ColumnKey | 'fitted' | 'failed' {
  if (item.design === 'Designing') return 'design';
  if (item.design === 'Review') return 'approve';
  return stageColumn(item);
}

export type Move =
  | { kind: 'design'; approve: true; to: ColumnKey; label: string }
  | { kind: 'job'; to: ColumnKey; label: string }
  | { kind: 'wait'; reason: string };

/**
 * What the card's next forward step is. Dropping a card, or pressing its button, does exactly this one step, the
 * same step the rest of the page offers. A card can only be dropped on the column its next step leads to.
 */
export function moveFor(item: BoardCase): Move | null {
  if (item.design === 'Designing') {
    return { kind: 'wait', reason: 'The simulated design tool is still working.' };
  }

  if (item.design === 'Review') {
    return {
      kind: 'design',
      approve: true,
      to:
        stageColumn(item) === 'fitted' || stageColumn(item) === 'failed'
          ? 'order'
          : (stageColumn(item) as ColumnKey),
      label: 'Approve design',
    };
  }

  const next = item.next;
  if (next?.blocked) {
    return { kind: 'wait', reason: next.blocked };
  }
  if (next && next.canAct === false) {
    return {
      kind: 'wait',
      reason: `${next.staffName ?? 'Another person'} does this step (${next.label}).`,
    };
  }

  if (!next) {
    if (item.stage === 'NeedsOrder') return { kind: 'wait', reason: 'Order this appliance first.' };
    if (item.stage === 'Waiting')
      return { kind: 'wait', reason: 'Schedule this print above first.' };
    return null;
  }

  const target: Record<string, ColumnKey> = {
    'start-setup': 'printing',
    'start-print': 'printing',
    release: 'finishing',
    'start-post-process': 'finishing',
    'confirm-ready': 'ready',
  };
  const to = target[next.action];
  return to ? { kind: 'job', to, label: next.label } : null;
}

/** Why a card cannot be dropped on a column, or null when it can. */
export function dropProblem(item: BoardCase, column: ColumnKey): string | null {
  const move = moveFor(item);
  if (!move) return 'There is nothing to do next for this appliance.';
  if (move.kind === 'wait') return move.reason;
  if (move.to !== column || columnOf(item) === column) {
    return `The next step is "${move.label}", which does not lead to that column.`;
  }

  return null;
}
