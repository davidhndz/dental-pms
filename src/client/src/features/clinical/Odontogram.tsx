import {
  permanentLower,
  permanentUpper,
  primaryLower,
  primaryUpper,
  toothLabel,
  toothName,
  type Dentition,
} from '../imaging/teeth';

export type ToothState = {
  number: number;
  examined: boolean;
  findings: string[];
  planned: string[];
  completed: string[];
};

const rows: Record<Dentition, { label: string; numbers: number[]; primary?: boolean }[]> = {
  Permanent: [
    { label: 'Upper teeth', numbers: permanentUpper },
    { label: 'Lower teeth', numbers: permanentLower },
  ],
  Primary: [
    { label: 'Upper primary teeth', numbers: primaryUpper, primary: true },
    { label: 'Lower primary teeth', numbers: primaryLower, primary: true },
  ],
  Mixed: [
    { label: 'Upper teeth', numbers: permanentUpper },
    { label: 'Upper primary teeth', numbers: primaryUpper, primary: true },
    { label: 'Lower primary teeth', numbers: primaryLower, primary: true },
    { label: 'Lower teeth', numbers: permanentLower },
  ],
};

export function Odontogram({
  teeth,
  selected,
  onSelect,
  dentition = 'Permanent',
  onDentition,
}: {
  teeth: ToothState[];
  selected?: number;
  onSelect: (number: number) => void;
  dentition?: Dentition;
  onDentition?: (dentition: Dentition) => void;
}) {
  const byNumber = new Map(teeth.map((tooth) => [tooth.number, tooth]));

  return (
    <section className="odontogram" aria-label="Tooth chart">
      <div className="tooth-orientation">
        <span>Patient right</span>
        {onDentition && (
          <div className="segmented" role="group" aria-label="Teeth shown">
            {(['Permanent', 'Mixed', 'Primary'] as const).map((option) => (
              <button
                key={option}
                type="button"
                aria-pressed={dentition === option}
                onClick={() => onDentition(option)}
              >
                {option}
              </button>
            ))}
          </div>
        )}
        <span>Patient left</span>
      </div>
      {rows[dentition].map(({ label, numbers, primary }) => (
        <div
          key={label}
          role="group"
          aria-label={label}
          className={`tooth-arch${primary ? ' primary' : ''}`}
        >
          {numbers.map((number) => {
            const tooth = byNumber.get(number);
            const status = tooth?.findings.length
              ? tooth.findings.join(', ')
              : tooth?.examined
                ? 'Examined'
                : 'Unexamined';
            const planned = tooth?.planned.join(', ');
            const completed = tooth?.completed.join(', ');
            const size = primary ? 0.82 : 1;
            return (
              <button
                key={number}
                type="button"
                className="tooth-control"
                aria-pressed={selected === number}
                title={toothName(number)}
                aria-label={`Tooth ${toothLabel(number)}: ${status}${planned ? `; Planned: ${planned}` : ''}${completed ? `; Completed: ${completed}` : ''}`}
                onClick={() => onSelect(number)}
              >
                <svg viewBox="0 0 32 38" width={32 * size} height={38 * size} aria-hidden="true">
                  <path
                    d="M6 13C4 6 9 2 16 4c7-2 12 2 10 9-1 5-4 7-4 12l-1 8c-.5 2.5-3 3-3.5 0L16 24l-1.5 9c-.5 3-3 2.5-3.5 0l-1-8c0-5-3-7-4-12Z"
                    fill={
                      tooth?.findings.length ? '#ffe8d9' : tooth?.examined ? '#def0e7' : '#f7faf8'
                    }
                    stroke="#2f574e"
                    strokeWidth="1.5"
                  />
                  {tooth?.findings.length ? (
                    <text x="16" y="16" textAnchor="middle" fontSize="12">
                      !
                    </text>
                  ) : null}
                  {planned ? <path d="M12 20h8" stroke="#254c8a" strokeWidth="3" /> : null}
                  {completed ? <circle cx="16" cy="26" r="2.5" fill="#452778" /> : null}
                </svg>
                <span>{toothLabel(number)}</span>
              </button>
            );
          })}
        </div>
      ))}
      <p className="muted">
        ! Note or finding · Line: planned treatment · Dot: completed treatment · Unexamined teeth
        have no recorded exam.
      </p>
    </section>
  );
}
