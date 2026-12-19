import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { ApiError } from '../../lib/http';
import {
  displaySites,
  finalizePerioExam,
  getPerioExam,
  listPerioExams,
  lowerRow,
  perioKeys,
  probingPath,
  savePerioExam,
  siteNames,
  startPerioExam,
  upperRow,
  type PerioExam,
  type PerioSummary,
  type PerioTooth,
} from './perio-api';

const molars = new Set([1, 2, 3, 14, 15, 16, 17, 18, 19, 30, 31, 32]);

/** The perio tab: past exams, and the chart for the open one. */
export function PerioPanel({
  patientId,
  active,
  canFinalize,
}: {
  patientId: string;
  active: boolean;
  canFinalize: boolean;
}) {
  const queryClient = useQueryClient();
  const exams = useQuery({
    queryKey: perioKeys.list(patientId),
    queryFn: ({ signal }) => listPerioExams(patientId, signal),
  });
  const [openId, setOpenId] = useState<string | null>(null);
  const start = useMutation({
    mutationFn: () => startPerioExam(patientId),
    onSuccess: async (exam) => {
      queryClient.setQueryData(perioKeys.exam(exam.id), exam);
      await queryClient.invalidateQueries({ queryKey: perioKeys.list(patientId) });
      setOpenId(exam.id);
    },
  });
  const draft = exams.data?.find((item) => !item.finalizedAt);

  if (openId)
    return (
      <PerioExamView
        id={openId}
        patientId={patientId}
        canFinalize={canFinalize}
        close={() => setOpenId(null)}
      />
    );

  return (
    <section className="surface form-surface perio-panel" aria-labelledby="perio-heading">
      <div className="section-heading">
        <h2 id="perio-heading">Perio charting</h2>
        {active && (
          <button
            className="primary-button"
            onClick={() => (draft ? setOpenId(draft.id) : start.mutate())}
            disabled={start.isPending}
          >
            {draft ? 'Continue draft exam' : 'Start perio exam'}
          </button>
        )}
      </div>
      {start.isError && (
        <p className="error" role="alert">
          {start.error.message}
        </p>
      )}
      {exams.isPending && <p role="status">Loading perio history…</p>}
      {exams.data?.length === 0 && (
        <p className="muted">No perio exams yet. Start one to chart pocket depths and bleeding.</p>
      )}
      {!!exams.data?.length && (
        <table className="data-table perio-history">
          <thead>
            <tr>
              <th>Date</th>
              <th>By</th>
              <th>Sites 4 mm+</th>
              <th>Sites 5 mm+</th>
              <th>Bleeding</th>
              <th>Status</th>
            </tr>
          </thead>
          <tbody>
            {exams.data.map((item) => (
              <tr key={item.id}>
                <td>
                  <button className="text-button" onClick={() => setOpenId(item.id)}>
                    {DateTime.fromISO(item.examinedAt).toLocaleString(DateTime.DATE_MED)}
                  </button>
                </td>
                <td>{item.examinerName}</td>
                <td>{item.summary.sites4Plus}</td>
                <td>{item.summary.sites5Plus}</td>
                <td>{item.summary.bleedingPercent}%</td>
                <td>{item.finalizedAt ? 'Final' : 'Draft'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

function PerioExamView({
  id,
  patientId,
  canFinalize,
  close,
}: {
  id: string;
  patientId: string;
  canFinalize: boolean;
  close: () => void;
}) {
  const exam = useQuery({
    queryKey: perioKeys.exam(id),
    queryFn: ({ signal }) => getPerioExam(id, signal),
  });
  if (exam.isPending) return <p role="status">Loading perio exam…</p>;
  if (exam.isError)
    return (
      <p className="error" role="alert">
        Unable to load this perio exam.
      </p>
    );
  return (
    <PerioEditor
      key={exam.data.id + (exam.data.finalizedAt ?? '')}
      exam={exam.data}
      patientId={patientId}
      canFinalize={canFinalize}
      close={close}
    />
  );
}

type Mode = 'depth' | 'recession';

function PerioEditor({
  exam,
  patientId,
  canFinalize,
  close,
}: {
  exam: PerioExam;
  patientId: string;
  canFinalize: boolean;
  close: () => void;
}) {
  const queryClient = useQueryClient();
  const readOnly = !!exam.finalizedAt;
  const [teeth, setTeeth] = useState<PerioTooth[]>(exam.teeth);
  const [notes, setNotes] = useState(exam.notes ?? '');
  const [version, setVersion] = useState(exam.version);
  const [summary, setSummary] = useState<PerioSummary>(exam.summary);
  const [dirty, setDirty] = useState(false);
  const [mode, setMode] = useState<Mode>('depth');
  const [cursor, setCursor] = useState(0);
  const [lastEntered, setLastEntered] = useState<number | null>(null);
  const [selectedTooth, setSelectedTooth] = useState<number | null>(null);
  const [problem, setProblem] = useState('');
  const grid = useRef<HTMLDivElement>(null);
  const path = useMemo(() => probingPath(teeth), [teeth]);
  const previous = useMemo(
    () => new Map(exam.previousTeeth.map((tooth) => [tooth.tooth, tooth])),
    [exam.previousTeeth],
  );
  const byNumber = useMemo(() => new Map(teeth.map((tooth) => [tooth.tooth, tooth])), [teeth]);
  const current = path[Math.min(cursor, path.length - 1)];

  const save = useMutation({
    mutationFn: () => savePerioExam(exam.id, version, teeth, notes),
    onSuccess: async (result) => {
      setVersion(result.version);
      setSummary(result.summary);
      setDirty(false);
      setProblem('');
      await queryClient.invalidateQueries({ queryKey: perioKeys.list(patientId) });
    },
    onError: (error) =>
      setProblem(
        error instanceof ApiError && error.status === 409
          ? 'Someone else changed this exam. Reload it to continue.'
          : error.message,
      ),
  });
  // Save a moment after typing stops, so a quick run of numbers is one request.
  const { mutate, isPending } = save;
  useEffect(() => {
    if (!dirty || readOnly || isPending) return;
    const timer = window.setTimeout(() => mutate(), 700);
    return () => window.clearTimeout(timer);
  }, [dirty, readOnly, isPending, mutate, teeth, notes]);

  const finalize = useMutation({
    mutationFn: () => finalizePerioExam(exam.id, version),
    onSuccess: async (done) => {
      queryClient.setQueryData(perioKeys.exam(exam.id), done);
      await queryClient.invalidateQueries({ queryKey: perioKeys.list(patientId) });
    },
  });

  function update(tooth: number, change: (item: PerioTooth) => PerioTooth) {
    if (readOnly) return;
    setTeeth((list) => list.map((item) => (item.tooth === tooth ? change(item) : item)));
    setDirty(true);
  }

  function setSite(index: number, value: number | null) {
    const cell = path[index];
    if (!cell) return;
    update(cell.tooth, (item) => {
      const field = mode === 'depth' ? 'depths' : 'recession';
      const values = [...item[field]];
      values[cell.site] = value;
      return { ...item, [field]: values };
    });
  }

  function toggle(index: number | null, field: 'bleeding' | 'suppuration') {
    const cell = index === null ? undefined : path[index];
    if (!cell) return;
    update(cell.tooth, (item) => {
      const values = [...item[field]];
      values[cell.site] = !values[cell.site];
      return { ...item, [field]: values };
    });
  }

  function onKey(event: KeyboardEvent<HTMLDivElement>) {
    if (readOnly || !path.length) return;
    const key = event.key;
    if (/^[0-9]$/.test(key)) {
      setSite(cursor, Number(key));
      setLastEntered(cursor);
      setCursor(Math.min(cursor + 1, path.length - 1));
    } else if (key === 'b' || key === 'B') {
      toggle(lastEntered ?? cursor, 'bleeding');
    } else if (key === 's' || key === 'S') {
      toggle(lastEntered ?? cursor, 'suppuration');
    } else if (key === 'ArrowRight' || key === ' ') {
      setCursor(Math.min(cursor + 1, path.length - 1));
    } else if (key === 'ArrowLeft') {
      setCursor(Math.max(cursor - 1, 0));
    } else if (key === 'Backspace' || key === 'Delete') {
      setSite(cursor, null);
      if (key === 'Backspace') setCursor(Math.max(cursor - 1, 0));
    } else if (key === 'r' || key === 'R') {
      setMode((value) => (value === 'depth' ? 'recession' : 'depth'));
    } else return;
    event.preventDefault();
  }

  const pathIndex = (tooth: number, site: number) =>
    path.findIndex((cell) => cell.tooth === tooth && cell.site === site);

  function siteCell(tooth: PerioTooth, site: number) {
    const index = pathIndex(tooth.tooth, site);
    const depth = tooth.depths[site];
    const recession = tooth.recession[site];
    const before = previous.get(tooth.tooth)?.depths[site];
    const shown = mode === 'depth' ? depth : recession;
    const change = depth != null && before != null ? depth - before : 0;
    const severity = depth == null ? '' : depth >= 5 ? ' deep' : depth >= 4 ? ' watch' : '';
    const label = `Tooth ${tooth.tooth} ${siteNames[site]}: ${depth ?? 'no'} mm pocket${
      recession != null ? `, ${recession} mm recession` : ''
    }${tooth.bleeding[site] ? ', bleeding' : ''}${before != null ? `, was ${before} mm` : ''}`;
    return (
      <button
        key={site}
        type="button"
        tabIndex={-1}
        aria-label={label}
        title={label}
        className={`perio-site${severity}${index === cursor && !readOnly ? ' cursor' : ''}${
          tooth.bleeding[site] ? ' bleeding' : ''
        }${tooth.suppuration[site] ? ' suppuration' : ''}`}
        onClick={() => {
          if (index >= 0) setCursor(index);
          grid.current?.focus();
        }}
      >
        <span className="perio-value">{shown ?? '·'}</span>
        {before != null && mode === 'depth' && (
          <span className={`perio-before${change >= 2 ? ' worse' : change <= -2 ? ' better' : ''}`}>
            {before}
          </span>
        )}
      </button>
    );
  }

  function toothButton(tooth: PerioTooth) {
    return (
      <button
        type="button"
        className={`perio-number${selectedTooth === tooth.tooth ? ' selected' : ''}`}
        onClick={() => setSelectedTooth(selectedTooth === tooth.tooth ? null : tooth.tooth)}
        aria-label={`Tooth ${tooth.tooth} details`}
      >
        {tooth.tooth}
        {!!tooth.mobility && <sup title="Mobility">M{tooth.mobility}</sup>}
        {!!tooth.furcation && <sup title="Furcation">F{tooth.furcation}</sup>}
      </button>
    );
  }

  function arch(
    numbers: number[],
    label: string,
    sides: ['facial' | 'lingual', 'facial' | 'lingual'],
  ) {
    return (
      <div className="perio-arch" role="group" aria-label={label}>
        {sides.map((side, sideIndex) => (
          <div className={`perio-row perio-${side}`} key={side}>
            <span className="perio-row-label">{side === 'facial' ? 'Facial' : 'Lingual'}</span>
            {numbers.map((number) => {
              const tooth = byNumber.get(number)!;
              return (
                <div key={number} className={`perio-tooth${tooth.missing ? ' missing' : ''}`}>
                  {sideIndex === 0 && label === 'Upper arch' && toothButton(tooth)}
                  {tooth.missing ? (
                    <span className="perio-missing">—</span>
                  ) : (
                    <div className="perio-sites">
                      {displaySites(number, side).map((site) => siteCell(tooth, site))}
                    </div>
                  )}
                  {sideIndex === 1 && label === 'Lower arch' && toothButton(tooth)}
                </div>
              );
            })}
          </div>
        ))}
      </div>
    );
  }

  const selected = selectedTooth ? byNumber.get(selectedTooth) : undefined;
  // Compare only a comparable exam: a half-charted mouth would look like a big improvement.
  const possible = teeth.filter((tooth) => !tooth.missing).length * 6;
  const prior =
    exam.previous && summary.sitesMeasured >= exam.previous.summary.sitesMeasured * 0.9
      ? exam.previous.summary
      : undefined;

  return (
    <section className="surface form-surface perio-editor" aria-label="Perio exam">
      <div className="section-heading">
        <div>
          <h2>
            Perio exam · {DateTime.fromISO(exam.examinedAt).toLocaleString(DateTime.DATE_MED)}
          </h2>
          <p className="muted">
            {exam.examinerName}
            {readOnly
              ? ` · finalized by ${exam.finalizedByName ?? 'staff'}`
              : save.isPending
                ? ' · saving…'
                : dirty
                  ? ' · unsaved'
                  : ' · saved'}
            {exam.previous &&
              ` · compared with ${DateTime.fromISO(exam.previous.examinedAt).toLocaleString(DateTime.DATE_MED)}`}
          </p>
        </div>
        <div className="inline-actions">
          {!readOnly && (
            <div className="segmented" role="group" aria-label="Entry mode">
              <button aria-pressed={mode === 'depth'} onClick={() => setMode('depth')}>
                Pocket depth
              </button>
              <button aria-pressed={mode === 'recession'} onClick={() => setMode('recession')}>
                Recession
              </button>
            </div>
          )}
          {!readOnly && canFinalize && (
            <button
              className="primary-button"
              disabled={dirty || save.isPending || finalize.isPending}
              onClick={() => finalize.mutate()}
            >
              Finalize exam
            </button>
          )}
          <button className="secondary-button" onClick={close}>
            Back to perio history
          </button>
        </div>
      </div>
      <dl className="perio-summary" aria-label="Perio summary">
        <SummaryItem label="Sites 4 mm+" now={summary.sites4Plus} before={prior?.sites4Plus} />
        <SummaryItem label="Sites 5 mm+" now={summary.sites5Plus} before={prior?.sites5Plus} />
        <SummaryItem
          label="Bleeding on probing"
          now={summary.bleedingPercent}
          before={prior?.bleedingPercent}
          unit="%"
        />
        <SummaryItem
          label="Deepest pocket"
          now={summary.deepestPocket}
          before={prior?.deepestPocket}
          unit=" mm"
        />
        <SummaryItem label={`Sites charted (of ${possible})`} now={summary.sitesMeasured} />
      </dl>
      {problem && (
        <p className="error" role="alert">
          {problem}
        </p>
      )}
      {finalize.isError && (
        <p className="error" role="alert">
          {finalize.error.message}
        </p>
      )}
      {!readOnly && (
        <p className="muted perio-help">
          Type a digit for each site; it moves along the usual path. <kbd>B</kbd> marks bleeding and{' '}
          <kbd>S</kbd> suppuration on the site just entered, <kbd>R</kbd> switches to recession,{' '}
          <kbd>←</kbd>/<kbd>→</kbd> move, <kbd>Backspace</kbd> clears.
          {current && (
            <strong>
              {' '}
              Next: tooth {current.tooth} {siteNames[current.site]} (
              {mode === 'depth' ? 'pocket' : 'recession'})
            </strong>
          )}
        </p>
      )}
      <div
        ref={grid}
        className="perio-grid"
        tabIndex={readOnly ? -1 : 0}
        role="application"
        aria-label="Perio chart. Type pocket depths in order."
        onKeyDown={onKey}
      >
        {arch(upperRow, 'Upper arch', ['facial', 'lingual'])}
        {arch(lowerRow, 'Lower arch', ['lingual', 'facial'])}
      </div>
      {selected && (
        <div className="perio-tooth-panel" role="group" aria-label={`Tooth ${selected.tooth}`}>
          <strong>Tooth {selected.tooth}</strong>
          <label>
            <input
              type="checkbox"
              checked={selected.missing}
              disabled={readOnly}
              onChange={(event) =>
                update(selected.tooth, (item) => ({ ...item, missing: event.target.checked }))
              }
            />{' '}
            Missing
          </label>
          <label>
            Mobility{' '}
            <select
              value={selected.mobility ?? ''}
              disabled={readOnly}
              onChange={(event) =>
                update(selected.tooth, (item) => ({
                  ...item,
                  mobility: event.target.value === '' ? null : Number(event.target.value),
                }))
              }
            >
              <option value="">—</option>
              {[0, 1, 2, 3].map((value) => (
                <option key={value} value={value}>
                  {value}
                </option>
              ))}
            </select>
          </label>
          {molars.has(selected.tooth) && (
            <label>
              Furcation{' '}
              <select
                value={selected.furcation ?? ''}
                disabled={readOnly}
                onChange={(event) =>
                  update(selected.tooth, (item) => ({
                    ...item,
                    furcation: event.target.value === '' ? null : Number(event.target.value),
                  }))
                }
              >
                <option value="">—</option>
                {[1, 2, 3].map((value) => (
                  <option key={value} value={value}>
                    Grade {value}
                  </option>
                ))}
              </select>
            </label>
          )}
          <span className="muted">
            Attachment loss:{' '}
            {selected.depths
              .map((depth, site) =>
                depth == null ? '·' : String(depth + (selected.recession[site] ?? 0)),
              )
              .join(' ')}{' '}
            mm
          </span>
        </div>
      )}
      <label className="perio-notes">
        Notes
        <textarea
          value={notes}
          maxLength={2000}
          rows={2}
          readOnly={readOnly}
          onChange={(event) => {
            setNotes(event.target.value);
            setDirty(true);
          }}
        />
      </label>
    </section>
  );
}

function SummaryItem({
  label,
  now,
  before,
  unit = '',
}: {
  label: string;
  now: number | null;
  before?: number | null;
  unit?: string;
}) {
  const change = now != null && before != null ? Math.round((now - before) * 10) / 10 : null;
  return (
    <div>
      <dt>{label}</dt>
      <dd>
        {now ?? '—'}
        {now != null && unit}
        {change != null && change !== 0 && (
          <span className={change > 0 ? 'perio-worse' : 'perio-better'}>
            {' '}
            {change > 0 ? '▲' : '▼'} {Math.abs(change)}
            {unit}
          </span>
        )}
      </dd>
    </div>
  );
}
