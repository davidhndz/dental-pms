import type { ReactNode } from 'react';
import type { BoardCase } from './production-api';
import type { NeedsYouRow, StepKind } from './production-summary';

const shown = 4;

/** The few things on the board that need a person now, each with the one button that deals with it. */
export function NeedsYouStrip({
  rows,
  doStep,
  show,
  busy,
  children,
}: {
  rows: NeedsYouRow[];
  doStep: (kind: StepKind, item: BoardCase) => void;
  show: (ids: string[], label: string) => void;
  /** Something above the rows (a plan to review) already needs the person. */
  busy: boolean;
  children?: ReactNode;
}) {
  const more = rows.slice(shown);
  return (
    <section className="needs-you" aria-label="Needs you">
      <h2>Needs you</h2>
      {children}
      {rows.length === 0 && !busy && (
        <p className="muted needs-none">Nothing needs you right now.</p>
      )}
      {rows.length > 0 && (
        <ul>
          {rows.slice(0, shown).map((row) => (
            <li key={row.key} className={`needs-row ${row.tone}`}>
              <span>{row.text}</span>
              <button
                type="button"
                className={row.tone === 'danger' ? 'primary-button' : 'secondary-button'}
                onClick={() =>
                  row.item && row.step ? doStep(row.step, row.item) : show(row.ids, row.text)
                }
              >
                {row.button}
                {row.item && (
                  <span className="visually-hidden">
                    {' '}
                    for {row.item.appliance}, {row.item.patientName}
                  </span>
                )}
              </button>
            </li>
          ))}
        </ul>
      )}
      {more.length > 0 && (
        <button
          type="button"
          className="text-button"
          onClick={() =>
            show(
              rows.flatMap((row) => row.ids),
              'Everything that needs you',
            )
          }
        >
          +{more.length} more
        </button>
      )}
    </section>
  );
}
