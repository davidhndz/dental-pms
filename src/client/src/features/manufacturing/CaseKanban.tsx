import { toothLabel } from '../imaging/teeth';
import { useState } from 'react';
import { Link } from 'react-router';
import type { CaseActions } from './CaseList';
import { columnOf, columns, dropProblem, moveFor, type ColumnKey } from './kanban';
import type { BoardCase } from './production-api';
import { stageText, whenLabel } from './production-labels';

type KanbanActions = CaseActions & {
  /** Approve the simulated design of this case. */
  approveDesign: (item: BoardCase) => void;
};

/**
 * The board as columns. A card moves forward by doing its next step: drag it to the next column or press its
 * button. Both run the same action the case drawer offers, so nothing here can skip a rule.
 */
export function CaseKanban({ cases, actions }: { cases: BoardCase[]; actions: KanbanActions }) {
  const [dragging, setDragging] = useState<BoardCase | null>(null);
  const [over, setOver] = useState<ColumnKey | null>(null);
  const [message, setMessage] = useState('');
  const footer = cases.filter((item) => ['failed', 'fitted'].includes(columnOf(item)));

  function step(item: BoardCase) {
    const move = moveFor(item);
    if (move?.kind === 'design') actions.approveDesign(item);
    else if (move?.kind === 'job') actions.advance(item);
    else if (item.stage === 'NeedsOrder') actions.order(item);
    else actions.select(item.id);
  }

  function drop(column: ColumnKey) {
    const item = dragging;
    setDragging(null);
    setOver(null);
    if (!item) return;
    const problem = dropProblem(item, column);
    if (problem) {
      setMessage(`Cannot move ${item.appliance} for ${item.patientName} there. ${problem}`);
      return;
    }

    setMessage('');
    step(item);
  }

  return (
    <section className="kanban" aria-label="Appliance board">
      <p className="muted kanban-hint">
        Drag a card to the next column, or press its button, to do its next step.
      </p>
      <p role="status" className="kanban-message">
        {message}
      </p>
      <div className="kanban-columns">
        {columns.map((column) => {
          const items = cases.filter((item) => columnOf(item) === column.key);
          return (
            <section
              key={column.key}
              className={`kanban-column${over === column.key ? ' over' : ''}`}
              aria-label={column.title}
              onDragOver={(event) => {
                if (!dragging) return;
                event.preventDefault();
                setOver(column.key);
              }}
              onDragLeave={() => setOver(null)}
              onDrop={(event) => {
                event.preventDefault();
                drop(column.key);
              }}
            >
              <h3>
                {column.title} <span className="count">{items.length}</span>
              </h3>
              <ul>
                {items.map((item) => (
                  <KanbanCard
                    key={item.id}
                    item={item}
                    actions={actions}
                    onStep={() => step(item)}
                    onDragStart={() => setDragging(item)}
                    onDragEnd={() => {
                      setDragging(null);
                      setOver(null);
                    }}
                  />
                ))}
              </ul>
            </section>
          );
        })}
      </div>
      {footer.length > 0 && (
        <section className="kanban-footer" aria-label="Failed and fitted">
          <h3>Failed and recently fitted</h3>
          <ul>
            {footer.map((item) => (
              <KanbanCard
                key={item.id}
                item={item}
                actions={actions}
                onStep={() =>
                  item.stage === 'Failed' ? actions.reprint(item) : actions.select(item.id)
                }
              />
            ))}
          </ul>
        </section>
      )}
    </section>
  );
}

function KanbanCard({
  item,
  actions,
  onStep,
  onDragStart,
  onDragEnd,
}: {
  item: BoardCase;
  actions: KanbanActions;
  onStep: () => void;
  onDragStart?: () => void;
  onDragEnd?: () => void;
}) {
  const move = moveFor(item);
  const waiting = move?.kind === 'wait';
  const label =
    item.stage === 'Failed'
      ? 'Reprint'
      : item.stage === 'Fitted'
        ? null
        : move?.kind === 'wait'
          ? item.stage === 'NeedsOrder'
            ? 'Order'
            : null
          : (move?.label ?? (item.stage === 'NeedsOrder' ? 'Order' : null));
  const draggable = !!onDragStart && !!move && !waiting;
  const when =
    item.stage === 'Scheduled' && item.plannedStart
      ? `Starts ${whenLabel(item.plannedStart, actions.zone)}`
      : item.readyAt && item.stage !== 'Ready' && item.stage !== 'Fitted'
        ? `Ready ${whenLabel(item.readyAt, actions.zone)}`
        : item.fittingStart
          ? `Fitting ${whenLabel(item.fittingStart, actions.zone)}`
          : item.neededBy
            ? `Needed ${whenLabel(item.neededBy, actions.zone)}`
            : '';

  return (
    <li
      id={`case-${item.id}`}
      className={`kanban-card${actions.selectedId === item.id ? ' selected' : ''}${item.attention ? ' alert' : ''}`}
      draggable={draggable}
      onDragStart={onDragStart}
      onDragEnd={onDragEnd}
    >
      <button type="button" className="case-title" onClick={() => actions.select(item.id)}>
        {item.appliance}
        {item.toothNumber ? ` · tooth ${toothLabel(item.toothNumber)}` : ''}
      </button>
      <Link to={`/patients/${item.patientId}`} className="case-patient">
        {item.patientName}
      </Link>
      <span className={`stage-chip stage-${item.stage}`}>{stageText(item)}</span>
      {item.stage === 'Printing' && (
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
      {item.printer && <span className="muted">{item.printer}</span>}
      {when && <span className="muted">{when}</span>}
      {item.attention && <span className="case-alert">{item.attention}</span>}
      {item.design === 'Designing' && <span className="muted">Simulated design in progress…</span>}
      {move?.kind === 'wait' && item.stage !== 'NeedsOrder' && item.design !== 'Designing' && (
        <span className="muted">{move.reason}</span>
      )}
      {label && (
        <button className="secondary-button" type="button" onClick={onStep}>
          {label}
          <span className="visually-hidden">
            {' '}
            for {item.appliance}, {item.patientName}
          </span>
        </button>
      )}
    </li>
  );
}
