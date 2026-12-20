import {
  isUpper,
  permanentLower,
  permanentUpper,
  primaryLower,
  primaryUpper,
  toothLabel,
  toothName,
  type Dentition,
} from '../imaging/teeth';
import {
  BOX,
  canalPath,
  crownPath,
  isGone,
  mesialOnRight,
  regionOf,
  rootPath,
  roots,
  surfaceRegions,
  type Mark,
  type Tone,
} from './tooth-drawing';

export type ToothState = {
  number: number;
  examined: boolean;
  findings: string[];
  planned: string[];
  completed: string[];
  marks: Mark[];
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

const toneColor: Record<Tone, string> = {
  problem: '#e0662a',
  existing: '#3d6fb6',
  planned: '#d32f2f',
  watch: '#7b5ea7',
};
const fillFor = (tone: Tone) => (tone === 'planned' ? 'url(#planned-hatch)' : toneColor[tone]);
const OUTLINE = '#55665f';

/**
 * The chart dentists know: every tooth drawn from the side with its crown and roots, and from above as the
 * five-surface diagram. Problems are orange, existing work blue, planned treatment red and hatched.
 */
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
      <svg width="0" height="0" aria-hidden="true" style={{ position: 'absolute' }}>
        <defs>
          <pattern
            id="planned-hatch"
            width="4"
            height="4"
            patternUnits="userSpaceOnUse"
            patternTransform="rotate(45)"
          >
            <rect width="4" height="4" fill="#fde3e3" />
            <line x1="0" y1="0" x2="0" y2="4" stroke={toneColor.planned} strokeWidth="2" />
          </pattern>
        </defs>
      </svg>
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
          className={`tooth-arch drawn${primary ? ' primary' : ''}`}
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
            const upper = isUpper(number);
            return (
              <button
                key={number}
                type="button"
                className="tooth-control drawn"
                aria-pressed={selected === number}
                title={toothName(number)}
                aria-label={`Tooth ${toothLabel(number)}: ${status}${planned ? `; Planned: ${planned}` : ''}${completed ? `; Completed: ${completed}` : ''}`}
                onClick={() => onSelect(number)}
              >
                {!upper && <span>{toothLabel(number)}</span>}
                <DrawnTooth
                  number={number}
                  marks={tooth?.marks ?? []}
                  examined={!!tooth?.examined}
                  primary={!!primary}
                />
                {upper && <span>{toothLabel(number)}</span>}
              </button>
            );
          })}
        </div>
      ))}
      <ul className="chart-legend" aria-label="Chart colours">
        <li>
          <i style={{ background: toneColor.problem }} /> Decay or fracture
        </li>
        <li>
          <i style={{ background: toneColor.existing }} /> Existing work
        </li>
        <li>
          <i className="hatch" /> Planned treatment
        </li>
        <li>
          <i style={{ background: toneColor.watch }} /> Watch or wear
        </li>
        <li>
          <i className="note-dot" /> Note
        </li>
        <li>
          <i className="faded" /> Not examined yet
        </li>
      </ul>
    </section>
  );
}

function DrawnTooth({
  number,
  marks,
  examined,
  primary,
}: {
  number: number;
  marks: Mark[];
  examined: boolean;
  primary: boolean;
}) {
  const upper = isUpper(number);
  const scale = primary ? 0.82 : 1;
  const gone = isGone(marks);
  const side = (
    <g transform={upper ? `translate(0 ${BOX.height}) scale(1 -1)` : undefined}>
      <SideView number={number} marks={marks} examined={examined} gone={gone} />
    </g>
  );
  const top = <TopView number={number} marks={marks} examined={examined} gone={gone} />;
  return (
    <svg viewBox="0 0 40 124" width={40 * scale} height={124 * scale} aria-hidden="true">
      {upper ? (
        <>
          {side}
          <g transform="translate(5 93)">{top}</g>
        </>
      ) : (
        <>
          <g transform="translate(5 1)">{top}</g>
          <g transform="translate(0 34)">{side}</g>
        </>
      )}
    </svg>
  );
}

type ViewProps = { number: number; marks: Mark[]; examined: boolean; gone: boolean };

/** The tooth from the cheek side, drawn as a lower tooth: crown on top, roots down. */
function SideView({ number, marks, examined, gone }: ViewProps) {
  const clip = `crown-clip-${number}`;
  const crown = crownPath(number);
  const implant = marks.find((mark) => mark.kind === 'implant');
  const mesialRight = mesialOnRight(number);
  const extraction = marks.find((mark) => mark.kind === 'extraction' && mark.tone === 'planned');

  return (
    <g>
      <g opacity={gone ? 0.25 : 1}>
        <defs>
          <clipPath id={clip}>
            <path d={crown} />
          </clipPath>
        </defs>
        {implant ? (
          <g>
            <rect
              x="15"
              y="38"
              width="10"
              height="42"
              rx="3"
              fill="#b8c1c8"
              stroke={toneColor[implant.tone]}
              strokeWidth="1.5"
            />
            {[44, 50, 56, 62, 68, 74].map((y) => (
              <line key={y} x1="14" y1={y} x2="26" y2={y + 2} stroke="#7d8890" strokeWidth="1" />
            ))}
          </g>
        ) : (
          roots(number).map((root) => (
            <path
              key={root.cx}
              d={rootPath(root)}
              fill="#f4ecd8"
              stroke={OUTLINE}
              strokeWidth="1"
            />
          ))
        )}
        <path
          d={crown}
          fill={examined ? '#fdfcf8' : '#eef1ef'}
          stroke={OUTLINE}
          strokeWidth="1.2"
        />
        <g clipPath={`url(#${clip})`}>
          {marks.map((mark, index) => {
            if (mark.kind === 'crown' || mark.kind === 'implant')
              return <path key={index} d={crown} fill={fillFor(mark.tone)} opacity={0.8} />;
            if (mark.kind !== 'surfaces' && mark.kind !== 'sealant') return null;
            return mark.surfaces.map((surface) => {
              const region = regionOf(surface);
              const fill = fillFor(mark.tone);
              const key = `${index}${surface}`;
              if (region === 'center')
                return <rect key={key} x="0" y="0" width="40" height="13" fill={fill} />;
              if (region === 'facial')
                return <ellipse key={key} cx="20" cy="24" rx="6" ry="7" fill={fill} />;
              if (region === 'lingual') return null;
              const onRight = (region === 'mesial') === mesialRight;
              return (
                <rect key={key} x={onRight ? 28 : 0} y="6" width="12" height="30" fill={fill} />
              );
            });
          })}
        </g>
        {marks.map((mark, index) => {
          const color = toneColor[mark.tone];
          if (mark.kind === 'rootCanal' && !implant)
            return roots(number).map((root) => (
              <path
                key={`${index}-${root.cx}`}
                d={canalPath(root)}
                stroke={color}
                strokeWidth="2.5"
                strokeDasharray={mark.tone === 'planned' ? '3 2' : undefined}
              />
            ));
          if (mark.kind === 'fracture')
            return (
              <polyline
                key={index}
                points="13,9 19,18 15,23 23,33"
                fill="none"
                stroke={color}
                strokeWidth="2"
              />
            );
          if (mark.kind === 'wear')
            return (
              <line key={index} x1="6" y1="8" x2="34" y2="8" stroke={color} strokeWidth="2.5" />
            );
          return null;
        })}
      </g>
      {(gone || extraction) && (
        <g stroke={extraction && !gone ? toneColor.planned : OUTLINE} strokeWidth="2.5">
          <line x1="4" y1="4" x2="36" y2="86" />
          <line x1="36" y1="4" x2="4" y2="86" />
        </g>
      )}
    </g>
  );
}

/** The biting surface as the usual five-region diagram, with watch and note markers in its corners. */
function TopView({ number, marks, examined, gone }: ViewProps) {
  const regions = surfaceRegions(number);
  const filled = new Map<string, Tone>();
  for (const mark of marks) {
    if (mark.kind === 'crown' || mark.kind === 'implant')
      for (const key of Object.keys(regions)) filled.set(key, mark.tone);
    if (mark.kind === 'surfaces' || mark.kind === 'sealant')
      for (const surface of mark.surfaces) filled.set(regionOf(surface), mark.tone);
  }
  const watch = marks.some((mark) => mark.kind === 'watch' || mark.kind === 'wear');
  const note = marks.some((mark) => mark.kind === 'note');
  return (
    <g>
      <g opacity={gone ? 0.3 : 1}>
        {Object.entries(regions).map(([key, d]) => {
          const tone = filled.get(key);
          return (
            <path
              key={key}
              d={d}
              fill={tone ? fillFor(tone) : examined ? '#fdfcf8' : '#eef1ef'}
              stroke={OUTLINE}
              strokeWidth="0.8"
            />
          );
        })}
      </g>
      {watch && (
        <circle cx="27" cy="3" r="3" fill={toneColor.watch} stroke="#fff" strokeWidth="0.8" />
      )}
      {note && <circle cx="3" cy="3" r="2.5" fill="#2f574e" stroke="#fff" strokeWidth="0.8" />}
    </g>
  );
}
