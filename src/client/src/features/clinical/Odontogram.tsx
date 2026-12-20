import type { CSSProperties } from 'react';
import {
  isPrimary,
  isUpper,
  permanentLower,
  permanentUpper,
  primaryLower,
  primaryUpper,
  toothLabel,
  toothName,
  type Dentition,
} from '../imaging/teeth';
import geometry from './tooth-chart-geometry.json';
import { isGone, type Mark, type Tone } from './tooth-drawing';
import type { ToothSurface } from './chart-api';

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
const tint = (tone: Tone) =>
  tone === 'planned'
    ? `repeating-linear-gradient(45deg, ${toneColor.planned} 0 2px, #fde3e3 2px 4px)`
    : toneColor[tone];

/**
 * The chart dentists know: every tooth from the cheek side with its roots, and from the biting surface. The teeth
 * are pictures rendered from Open Dental's tooth models (via OpenPMS Dental, AGPL v3, see public/teeth/NOTICE.md);
 * work and problems are coloured onto the surfaces they touch. Problems are orange, existing work blue, planned
 * treatment red and hatched.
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

/** One rendered picture per tooth, in strips of 52: teeth 1 to 32, then A to T. Each cell is 12 mm wide. */
const CELL_WIDTH = 48;
const STRIP = 52;
const HEIGHT = { facial: 114, occlusal: 52 } as const;
type View = keyof typeof HEIGHT;

const cellOf = (tooth: number) => (isPrimary(tooth) ? 32 + tooth - 101 : tooth - 1);

function picture(view: View, layer: string, tooth: number, mask: boolean): CSSProperties {
  const url = `url(/teeth/${view}-${layer}.png)`;
  const size = `${CELL_WIDTH * STRIP}px ${HEIGHT[view]}px`;
  const position = `${-cellOf(tooth) * CELL_WIDTH}px 0`;
  return mask
    ? {
        maskImage: url,
        maskSize: size,
        maskPosition: position,
        WebkitMaskImage: url,
        WebkitMaskSize: size,
        WebkitMaskPosition: position,
      }
    : { backgroundImage: url, backgroundSize: size, backgroundPosition: position };
}

/** Which rendered surface layer a charted surface colours. Lingual is only seen from the biting side. */
const surfaceLayer: Record<ToothSurface, string> = {
  Mesial: 'M',
  Distal: 'D',
  Facial: 'F',
  Lingual: 'L',
  Occlusal: 'O',
  Incisal: 'O',
};

function tints(view: View, tooth: number, marks: Mark[]) {
  const layers: { layer: string; tone: Tone }[] = [];
  for (const mark of marks) {
    if (mark.kind === 'crown' || mark.kind === 'implant')
      layers.push({ layer: 'crown', tone: mark.tone });
    if (mark.kind === 'surfaces' || mark.kind === 'sealant')
      for (const surface of mark.surfaces) {
        const layer = surfaceLayer[surface];
        if (view === 'facial' && layer === 'L') continue;
        layers.push({ layer, tone: mark.tone });
      }
  }
  return layers.map(({ layer, tone }, index) => (
    <i
      key={`${index}${layer}`}
      className="tooth-layer tint"
      style={{ ...picture(view, layer, tooth, true), background: tint(tone) }}
    />
  ));
}

function DrawnTooth({
  number,
  marks,
  examined,
}: {
  number: number;
  marks: Mark[];
  examined: boolean;
}) {
  const upper = isUpper(number);
  const gone = isGone(marks);
  const implant = marks.some((mark) => mark.kind === 'implant');
  const extraction = marks.find((mark) => mark.kind === 'extraction' && mark.tone === 'planned');
  const canal = marks.find((mark) => mark.kind === 'rootCanal');
  const watch = marks.some((mark) => mark.kind === 'watch' || mark.kind === 'wear');
  const note = marks.some((mark) => mark.kind === 'note');
  const label = toothLabel(number);
  const lines = (geometry.canals as Record<string, number[][][]>)[label] ?? [];
  // How far into the crown from its biting edge, in the 48 x 114 cell: crowns point down on upper teeth.
  const edge = (geometry.edges as Record<string, number>)[label] ?? (upper ? 100 : 14);
  const state = gone ? ' gone' : examined ? '' : ' unexamined';
  const crownY = (depth: number) => (upper ? edge - depth : edge + depth);

  const side = (
    <span className={`tooth-view facial${state}`}>
      {implant ? (
        <>
          <i className="tooth-layer" style={picture('facial', 'implant', number, false)} />
          <i className="tooth-layer" style={picture('facial', 'crownbase', number, false)} />
        </>
      ) : (
        <i className="tooth-layer" style={picture('facial', 'base', number, false)} />
      )}
      {!gone && tints('facial', number, marks)}
      <svg viewBox="0 0 48 114" aria-hidden="true">
        {canal &&
          !implant &&
          !gone &&
          lines.map((line, index) => (
            <polyline
              key={index}
              points={line.map(([x, y]) => `${x},${y}`).join(' ')}
              fill="none"
              stroke={toneColor[canal.tone]}
              strokeWidth="2.2"
              strokeLinecap="round"
              strokeDasharray={canal.tone === 'planned' ? '3 2' : undefined}
            />
          ))}
        {!gone &&
          marks.map((mark, index) => {
            const color = toneColor[mark.tone];
            if (mark.kind === 'fracture')
              return (
                <polyline
                  key={index}
                  points={[
                    [18, 3],
                    [26, 13],
                    [21, 19],
                    [29, 29],
                  ]
                    .map(([x, y]) => `${x},${crownY(y)}`)
                    .join(' ')}
                  fill="none"
                  stroke={color}
                  strokeWidth="2"
                />
              );
            if (mark.kind === 'wear')
              return (
                <line
                  key={index}
                  x1="13"
                  x2="35"
                  y1={crownY(2)}
                  y2={crownY(2)}
                  stroke={color}
                  strokeWidth="2.5"
                />
              );
            return null;
          })}
        {extraction && !gone && (
          <g stroke={toneColor.planned} strokeWidth="2.5">
            <line x1="6" y1="6" x2="42" y2="108" />
            <line x1="42" y1="6" x2="6" y2="108" />
          </g>
        )}
      </svg>
    </span>
  );
  const top = (
    <span className={`tooth-view occlusal${state}`}>
      <i className="tooth-layer" style={picture('occlusal', 'base', number, false)} />
      {!gone && tints('occlusal', number, marks)}
      {watch && <b className="tooth-dot watch" />}
      {note && <b className="tooth-dot note" />}
    </span>
  );
  return (
    <span className="tooth-picture" aria-hidden="true">
      {upper ? (
        <>
          {side}
          {top}
        </>
      ) : (
        <>
          {top}
          {side}
        </>
      )}
    </span>
  );
}
