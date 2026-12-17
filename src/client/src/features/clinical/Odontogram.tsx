type ToothState = {
  number: number;
  examined: boolean;
  findings: string[];
  planned: string[];
  completed: string[];
};

const arches = [
  { label: 'Upper teeth', numbers: Array.from({ length: 16 }, (_, index) => index + 1) },
  { label: 'Lower teeth', numbers: Array.from({ length: 16 }, (_, index) => 32 - index) },
];

export function Odontogram({
  teeth,
  selected,
  onSelect,
}: {
  teeth: ToothState[];
  selected?: number;
  onSelect: (number: number) => void;
}) {
  const byNumber = new Map(teeth.map((tooth) => [tooth.number, tooth]));

  return (
    <section className="odontogram" aria-label="Permanent tooth chart">
      <div className="tooth-orientation">
        <span>Patient right</span>
        <span>Patient left</span>
      </div>
      {arches.map(({ label, numbers }) => (
        <div key={label} role="group" aria-label={label} className="tooth-arch">
          {numbers.map((number) => {
            const tooth = byNumber.get(number);
            const status = tooth?.findings.length
              ? tooth.findings.join(', ')
              : tooth?.examined
                ? 'Examined'
                : 'Unexamined';
            const planned = tooth?.planned.join(', ');
            const completed = tooth?.completed.join(', ');
            return (
              <button
                key={number}
                type="button"
                className="tooth-control"
                aria-pressed={selected === number}
                aria-label={`Tooth ${number}: ${status}${planned ? `; Planned: ${planned}` : ''}${completed ? `; Completed: ${completed}` : ''}`}
                onClick={() => onSelect(number)}
              >
                <svg viewBox="0 0 32 38" width="32" height="38" aria-hidden="true">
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
                <span>{number}</span>
              </button>
            );
          })}
        </div>
      ))}
      <p className="muted">
        ! Recorded finding · Line: planned treatment · Dot: completed treatment · Unexamined teeth
        have no recorded exam.
      </p>
    </section>
  );
}
