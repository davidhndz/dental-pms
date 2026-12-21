import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useRef, useState, type FormEvent, type PointerEvent } from 'react';
import { ApiError } from '../../lib/http';
import { chartFlagsKey, chartHistory, findingTitle, loadChartFlags } from '../clinical/chart-api';
import { ToothNoteForm, type NotePin } from '../clinical/ToothNoteForm';
import { conditionColor } from './scan-math';
import {
  addAnnotation,
  deleteAnnotation,
  imageKeys,
  imageKinds,
  imageUrl,
  listAnnotations,
  listImages,
  measureLabel,
  parseTeeth,
  seriesRows,
  updateImage,
  uploadImage,
  type ClinicalImage,
  type ImageKind,
} from './image-api';
import { practiceDate, practiceDateTime } from '../../lib/practice-time';

const problem = (error: unknown, fallback: string) =>
  error instanceof ApiError ? error.message : fallback;
const day = (value: string) => practiceDate(value);
/** "#2–5, 12, 28–31": runs of neighbouring teeth shown as ranges. */
export function teethText(teeth: number[]) {
  if (!teeth.length) return 'No teeth tagged';
  const runs: string[] = [];
  for (let index = 0; index < teeth.length; index++) {
    let end = index;
    while (end + 1 < teeth.length && teeth[end + 1] === teeth[end]! + 1) end++;
    runs.push(end > index ? `${teeth[index]}–${teeth[end]}` : `${teeth[index]}`);
    index = end;
  }
  return `#${runs.join(', ')}`;
}

/** Chart notes shared with the X-rays: shown on the film, and added from it when the user can write the chart. */
export type ToothNotes = {
  canWrite: boolean;
  /** Pins a new note on the 3D scan too, when the chart is open beside the X-ray. */
  pinFor?: (tooth: number) => NotePin | null;
};

/**
 * The patient's X-rays and photos. The most recent set is laid out as a full-mouth series (bitewings and periapicals
 * in their usual places, panoramic on top); everything else is listed below by date. Opening an image shows the viewer.
 */
export function XrayPanel({
  patientId,
  active,
  canMark,
  tooth,
  onCite,
  notes,
  onShowTooth,
}: {
  patientId: string;
  active: boolean;
  canMark: boolean;
  /** Chart notes for the teeth on each film, when the user can read the chart. */
  notes?: ToothNotes;
  /** Open this tooth on the chart and 3D scan. */
  onShowTooth?: (tooth: number) => void;
  /** Only images that show this tooth, when set (the chart's selected tooth). */
  tooth?: number;
  /** Start a chart note on this tooth citing the image, when offered. */
  onCite?: (image: ClinicalImage) => void;
}) {
  const [open, setOpen] = useState<string | null>(null);
  const [uploading, setUploading] = useState(false);
  const images = useQuery({
    queryKey: imageKeys.list(patientId, tooth),
    queryFn: ({ signal }) => listImages(patientId, tooth, signal),
  });
  const selected = images.data?.find((item) => item.id === open);

  if (selected)
    return (
      <XrayViewer
        image={selected}
        canMark={canMark && active}
        canEdit={active}
        onClose={() => setOpen(null)}
        onCite={onCite}
        notes={notes}
        onShowTooth={onShowTooth}
      />
    );

  const list = images.data ?? [];
  // The full-mouth series: images taken within 30 days of the newest X-ray, mounted as a dentist would.
  const xrays = list.filter((item) => item.kind !== 'Photo' && item.kind !== 'Other');
  const newest = xrays[0] ? new Date(xrays[0].takenAt).getTime() : 0;
  const series = seriesRows(
    xrays.filter((image) => newest - new Date(image.takenAt).getTime() <= 30 * 86_400_000),
  );
  const thumb = (image: ClinicalImage) => (
    <Thumb
      key={image.id}
      image={image}
      label={teethText(image.teeth)}
      onOpen={() => setOpen(image.id)}
    />
  );

  return (
    <section className="xray-panel" aria-label="X-rays and photos">
      <div className="section-heading">
        <div>
          <h3>{tooth ? `X-rays showing tooth ${tooth}` : 'X-rays and photos'}</h3>
          {!!xrays.length && !tooth && (
            <small className="muted">Latest series taken {day(xrays[0]!.takenAt)}</small>
          )}
        </div>
        {active && !uploading && !tooth && (
          <button className="primary-button" onClick={() => setUploading(true)}>
            Upload image
          </button>
        )}
      </div>
      {uploading && <UploadForm patientId={patientId} onDone={() => setUploading(false)} />}
      {images.isPending ? (
        <p role="status">Loading images…</p>
      ) : images.isError ? (
        <p className="error" role="alert">
          {problem(images.error, 'Unable to load images.')}
        </p>
      ) : !list.length ? (
        <p className="muted">
          {tooth ? 'No X-rays show this tooth yet.' : 'No X-rays or photos yet.'}
        </p>
      ) : tooth ? (
        <div className="xray-strip">
          {list.map((image) => (
            <Thumb key={image.id} image={image} onOpen={() => setOpen(image.id)} />
          ))}
        </div>
      ) : (
        <>
          {xrays.length > 0 && (
            <div className="fmx" aria-label="Full-mouth series">
              {series.pano && <div className="fmx-row fmx-pano">{thumb(series.pano)}</div>}
              <div className="fmx-row" aria-label="Upper teeth">
                {series.upper.length ? (
                  series.upper.map(thumb)
                ) : (
                  <div className="fmx-empty">Upper periapicals</div>
                )}
              </div>
              <div className="fmx-row fmx-bitewings" aria-label="Bitewings">
                {series.bwRight ? (
                  thumb(series.bwRight)
                ) : (
                  <div className="fmx-empty">Right bitewing</div>
                )}
                {series.bwLeft ? (
                  thumb(series.bwLeft)
                ) : (
                  <div className="fmx-empty">Left bitewing</div>
                )}
              </div>
              <div className="fmx-row" aria-label="Lower teeth">
                {series.lower.length ? (
                  series.lower.map(thumb)
                ) : (
                  <div className="fmx-empty">Lower periapicals</div>
                )}
              </div>
            </div>
          )}
          <h4>All images</h4>
          <table className="data-table compact">
            <thead>
              <tr>
                <th>Taken</th>
                <th>Type</th>
                <th>Teeth</th>
                <th>Marks</th>
                <th>Added by</th>
              </tr>
            </thead>
            <tbody>
              {list.map((image) => (
                <tr key={image.id}>
                  <td>
                    <button className="text-button" onClick={() => setOpen(image.id)}>
                      {day(image.takenAt)}
                    </button>
                  </td>
                  <td>{image.kind}</td>
                  <td>{teethText(image.teeth)}</td>
                  <td>{image.annotations || '—'}</td>
                  <td>{image.uploadedBy}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </section>
  );
}

function Thumb({
  image,
  label,
  onOpen,
}: {
  image: ClinicalImage;
  label?: string;
  onOpen: () => void;
}) {
  return (
    <button
      className="xray-thumb"
      onClick={onOpen}
      aria-label={`Open ${image.kind.toLowerCase()} ${teethText(image.teeth)} from ${day(image.takenAt)}`}
    >
      <img src={imageUrl(image.id)} alt="" loading="lazy" />
      <span>
        {label ?? image.kind} · {day(image.takenAt)}
        {image.annotations > 0 && ` · ${image.annotations} marks`}
      </span>
    </button>
  );
}

function UploadForm({ patientId, onDone }: { patientId: string; onDone: () => void }) {
  const queryClient = useQueryClient();
  const [file, setFile] = useState<File | null>(null);
  const [kind, setKind] = useState<ImageKind>('Bitewing');
  const [teeth, setTeeth] = useState('');
  const [taken, setTaken] = useState('');
  const parsed = parseTeeth(teeth);
  const upload = useMutation({
    mutationFn: () =>
      uploadImage(patientId, file!, {
        kind,
        teeth: parsed ?? [],
        takenAt: taken ? new Date(taken).toISOString() : '',
      }),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['images', patientId] });
      onDone();
    },
  });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (file && parsed) upload.mutate();
  };

  return (
    <form className="inline-form xray-upload" onSubmit={submit}>
      <label>
        Image file
        <input
          type="file"
          accept="image/png,image/jpeg"
          required
          onChange={(event) => setFile(event.target.files?.[0] ?? null)}
        />
      </label>
      <label>
        Type
        <select value={kind} onChange={(event) => setKind(event.target.value as ImageKind)}>
          {imageKinds.map((item) => (
            <option key={item}>{item}</option>
          ))}
        </select>
      </label>
      <label>
        Teeth shown
        <input
          value={teeth}
          placeholder="e.g. 2-5, 28-31"
          onChange={(event) => setTeeth(event.target.value)}
          aria-invalid={!parsed}
        />
      </label>
      <label>
        Taken
        <input
          type="datetime-local"
          value={taken}
          onChange={(event) => setTaken(event.target.value)}
        />
      </label>
      {!parsed && <p className="error">Teeth are numbers from 1 to 32, like 3, 14 or 2-5.</p>}
      {upload.isError && (
        <p className="error" role="alert">
          {problem(upload.error, 'Unable to upload the image.')}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={!file || !parsed || upload.isPending}>
          {upload.isPending ? 'Uploading…' : 'Upload'}
        </button>
        <button type="button" className="secondary-button" onClick={onDone}>
          Cancel
        </button>
      </div>
    </form>
  );
}

type Tool = 'look' | 'note' | 'tooth' | 'measure';

/**
 * Brightness, contrast, invert and zoom change only how the image is shown. Notes and measurements are saved apart
 * from the image, in image coordinates from 0 to 1, so the original file never changes.
 */
export function XrayViewer({
  image,
  canMark,
  canEdit,
  onClose,
  onCite,
  notes,
  onShowTooth,
}: {
  image: ClinicalImage;
  canMark: boolean;
  canEdit: boolean;
  onClose: () => void;
  onCite?: (image: ClinicalImage) => void;
  notes?: ToothNotes;
  onShowTooth?: (tooth: number) => void;
}) {
  const queryClient = useQueryClient();
  const [noteTooth, setNoteTooth] = useState<number>();
  // The same chart notes the chart and 3D scan show, for the teeth on this film.
  const chart = useQuery({
    queryKey: ['chart', image.patientId, 'all'],
    queryFn: ({ signal }) => chartHistory(image.patientId, undefined, signal),
    enabled: !!notes,
  });
  const flags = useQuery({
    queryKey: chartFlagsKey,
    queryFn: ({ signal }) => loadChartFlags(signal),
    enabled: !!notes?.canWrite,
    staleTime: 5 * 60_000,
  });
  const toothNotes = (chart.data?.current ?? []).filter((item) =>
    image.teeth.includes(item.toothNumber),
  );
  const pinnedNotes = toothNotes.filter(
    (item) => item.imageId === image.id && item.imageX != null && item.imageY != null,
  );
  const [brightness, setBrightness] = useState(100);
  const [contrast, setContrast] = useState(100);
  const [invert, setInvert] = useState(false);
  const [zoom, setZoom] = useState(1);
  const [tool, setTool] = useState<Tool>('look');
  const [start, setStart] = useState<{ x: number; y: number } | null>(null);
  const [draft, setDraft] = useState<{ x: number; y: number; x2?: number; y2?: number } | null>(
    null,
  );
  const [text, setText] = useState('');
  const [size, setSize] = useState({ width: 0, height: 0 });
  const [editing, setEditing] = useState(false);
  const frame = useRef<HTMLDivElement>(null);

  const marks = useQuery({
    queryKey: imageKeys.annotations(image.id),
    queryFn: ({ signal }) => listAnnotations(image.id, signal),
  });
  const refresh = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: imageKeys.annotations(image.id) }),
      queryClient.invalidateQueries({ queryKey: ['images', image.patientId] }),
    ]);
  const add = useMutation({
    mutationFn: (values: Parameters<typeof addAnnotation>[1]) => addAnnotation(image.id, values),
    onSuccess: async () => {
      setDraft(null);
      setText('');
      await refresh();
    },
  });
  const removeMark = useMutation({ mutationFn: deleteAnnotation, onSuccess: refresh });

  const point = (event: PointerEvent) => {
    const box = frame.current!.getBoundingClientRect();
    return {
      x: Math.min(1, Math.max(0, (event.clientX - box.left) / box.width)),
      y: Math.min(1, Math.max(0, (event.clientY - box.top) / box.height)),
    };
  };
  const down = (event: PointerEvent) => {
    if (tool === 'look') return;
    const at = point(event);
    if (tool === 'note') setDraft(at);
    else if (tool === 'tooth') {
      setDraft(at);
      setNoteTooth(image.teeth.length === 1 ? image.teeth[0] : undefined);
    } else {
      // Keep receiving the drag even when it leaves the image.
      event.currentTarget.setPointerCapture?.(event.pointerId);
      setStart(at);
      setDraft({ x: at.x, y: at.y, x2: at.x, y2: at.y });
    }
  };
  const move = (event: PointerEvent) => {
    if (tool === 'measure' && start) {
      const at = point(event);
      setDraft({ x: start.x, y: start.y, x2: at.x, y2: at.y });
    }
  };
  const up = (event: PointerEvent) => {
    if (tool !== 'measure' || !start) return;
    // The release point is the end of the line, whether or not any move arrived before it.
    const at = point(event);
    setStart(null);
    if (Math.hypot(at.x - start.x, at.y - start.y) < 0.01) setDraft(null);
    else setDraft({ x: start.x, y: start.y, x2: at.x, y2: at.y });
  };
  const save = (event: FormEvent) => {
    event.preventDefault();
    if (!draft) return;
    add.mutate(
      tool === 'measure'
        ? {
            kind: 'measure',
            x1: draft.x,
            y1: draft.y,
            x2: draft.x2,
            y2: draft.y2,
            text: text || undefined,
          }
        : { kind: 'note', x1: draft.x, y1: draft.y, text },
    );
  };

  const shown = [...(marks.data ?? [])];
  return (
    <section className="xray-viewer" aria-label="X-ray viewer">
      <div className="section-heading">
        <div>
          <h3>
            {image.kind} · {teethText(image.teeth)}
          </h3>
          <small className="muted">
            Taken {practiceDateTime(image.takenAt)} · added by {image.uploadedBy}
            {image.notes ? ` · ${image.notes}` : ''}
          </small>
          {onShowTooth && image.teeth.length > 0 && (
            <div className="tooth-chips" role="group" aria-label="Teeth on this image">
              {image.teeth.map((tooth) => (
                <button
                  key={tooth}
                  className="tooth-chip"
                  aria-label={`Show tooth ${tooth} on the chart and 3D scan`}
                  onClick={() => onShowTooth(tooth)}
                >
                  #{tooth}
                </button>
              ))}
            </div>
          )}
        </div>
        <div className="inline-actions">
          {onCite && (
            <button className="secondary-button" onClick={() => onCite(image)}>
              Add chart note from this image
            </button>
          )}
          {canEdit && !editing && (
            <button className="secondary-button" onClick={() => setEditing(true)}>
              Edit details
            </button>
          )}
          <button className="text-button" onClick={onClose}>
            Back to images
          </button>
        </div>
      </div>
      {editing && <DetailsForm image={image} onDone={() => setEditing(false)} />}
      <div className="xray-tools" role="toolbar" aria-label="Viewer tools">
        <label>
          Brightness
          <input
            type="range"
            min={40}
            max={200}
            value={brightness}
            onChange={(event) => setBrightness(Number(event.target.value))}
          />
        </label>
        <label>
          Contrast
          <input
            type="range"
            min={40}
            max={250}
            value={contrast}
            onChange={(event) => setContrast(Number(event.target.value))}
          />
        </label>
        <label className="checkbox-row">
          <input
            type="checkbox"
            checked={invert}
            onChange={(event) => setInvert(event.target.checked)}
          />
          Invert
        </label>
        <label>
          Zoom
          <select value={zoom} onChange={(event) => setZoom(Number(event.target.value))}>
            {[1, 1.5, 2, 3].map((value) => (
              <option key={value} value={value}>
                {value * 100}%
              </option>
            ))}
          </select>
        </label>
        <button
          className="text-button"
          onClick={() => {
            setBrightness(100);
            setContrast(100);
            setInvert(false);
            setZoom(1);
          }}
        >
          Reset
        </button>
        {canMark && (
          <div className="segmented" role="group" aria-label="Mark tool">
            {(notes?.canWrite && image.teeth.length
              ? (['look', 'tooth', 'note', 'measure'] as const)
              : (['look', 'note', 'measure'] as const)
            ).map((item) => (
              <button
                key={item}
                className={tool === item ? 'active' : ''}
                aria-pressed={tool === item}
                onClick={() => {
                  setTool(item);
                  setDraft(null);
                }}
              >
                {item === 'look'
                  ? 'View'
                  : item === 'tooth'
                    ? 'Tooth note'
                    : item === 'note'
                      ? 'Image note'
                      : 'Ruler'}
              </button>
            ))}
          </div>
        )}
      </div>
      {tool !== 'look' && !draft && (
        <p className="muted" role="status">
          {tool === 'tooth'
            ? notes?.pinFor
              ? 'Click the tooth on the image. The note is saved to the chart and pinned on the 3D scan too.'
              : 'Click the tooth on the image. The note is saved to the chart, so it shows with this tooth on the chart and 3D scan.'
            : tool === 'note'
              ? 'Click the image where the note belongs. Image notes stay on this X-ray.'
              : 'Drag across the image to measure.'}
        </p>
      )}
      <div className="xray-stage">
        <div
          ref={frame}
          className={`xray-frame tool-${tool}`}
          style={{
            // At 100% the whole image fits: full width, or less for tall images so it fits the screen's height.
            width: `min(${zoom * 100}%, ${zoom * 68}vh * ${size.width && size.height ? size.width / size.height : 4 / 3})`,
          }}
          onPointerDown={down}
          onPointerMove={move}
          onPointerUp={up}
        >
          <img
            src={imageUrl(image.id)}
            alt={`${image.kind} X-ray, ${teethText(image.teeth)}`}
            draggable={false}
            onLoad={(event) =>
              setSize({
                width: event.currentTarget.naturalWidth,
                height: event.currentTarget.naturalHeight,
              })
            }
            style={{
              filter: `brightness(${brightness}%) contrast(${contrast}%)${invert ? ' invert(1)' : ''}`,
            }}
          />
          <svg
            className="xray-marks"
            viewBox="0 0 1000 1000"
            preserveAspectRatio="none"
            aria-hidden="true"
          >
            {shown.map((mark) =>
              mark.kind === 'measure' ? (
                <line
                  key={mark.id}
                  x1={mark.x1 * 1000}
                  y1={mark.y1 * 1000}
                  x2={(mark.x2 ?? mark.x1) * 1000}
                  y2={(mark.y2 ?? mark.y1) * 1000}
                />
              ) : null,
            )}
            {draft?.x2 !== undefined && (
              <line
                className="draft"
                x1={draft.x * 1000}
                y1={draft.y * 1000}
                x2={draft.x2 * 1000}
                y2={(draft.y2 ?? draft.y) * 1000}
              />
            )}
          </svg>
          {shown.map((mark, index) => (
            <span
              key={mark.id}
              className={`xray-pin ${mark.kind}`}
              style={{
                left: `${((mark.kind === 'measure' ? ((mark.x2 ?? mark.x1) + mark.x1) / 2 : mark.x1) * 100).toFixed(2)}%`,
                top: `${((mark.kind === 'measure' ? ((mark.y2 ?? mark.y1) + mark.y1) / 2 : mark.y1) * 100).toFixed(2)}%`,
              }}
            >
              {mark.kind === 'measure' ? measureLabel(mark, size, image.pixelSpacingMm) : index + 1}
            </span>
          ))}
          {pinnedNotes.map((item) => (
            <span
              key={item.id}
              className="xray-pin tooth"
              title={`Tooth ${item.toothNumber}: ${findingTitle(item.condition)}${item.note ? ` — ${item.note}` : ''}`}
              style={{
                left: `${(item.imageX! * 100).toFixed(2)}%`,
                top: `${(item.imageY! * 100).toFixed(2)}%`,
                borderColor: conditionColor(item.condition),
              }}
            >
              #{item.toothNumber}
            </span>
          ))}
          {draft && draft.x2 === undefined && (
            <span
              className="xray-pin note draft"
              style={{ left: `${draft.x * 100}%`, top: `${draft.y * 100}%` }}
            >
              +
            </span>
          )}
        </div>
      </div>
      {draft && tool === 'tooth' && notes && (
        <div className="sub-form" aria-label="New tooth note">
          <div className="tooth-chips" role="group" aria-label="Which tooth">
            <span className="muted">Tooth</span>
            {image.teeth.map((tooth) => (
              <button
                key={tooth}
                className={noteTooth === tooth ? 'tooth-chip selected' : 'tooth-chip'}
                aria-pressed={noteTooth === tooth}
                onClick={() => setNoteTooth(tooth)}
              >
                #{tooth}
              </button>
            ))}
          </div>
          {noteTooth ? (
            <ToothNoteForm
              key={`${noteTooth}-${draft.x}-${draft.y}`}
              patientId={image.patientId}
              tooth={noteTooth}
              flags={flags.data?.flags ?? []}
              imageId={image.id}
              imagePoint={{ x: draft.x, y: draft.y }}
              pinFor={notes.pinFor}
              onDone={() => {
                setDraft(null);
                setNoteTooth(undefined);
              }}
            />
          ) : (
            <p className="muted">Choose which tooth this note is about.</p>
          )}
        </div>
      )}
      {draft && tool !== 'tooth' && (
        <form className="inline-form" onSubmit={save}>
          {tool === 'measure' && size.width > 0 && (
            <strong>
              {measureLabel(
                { x1: draft.x, y1: draft.y, x2: draft.x2 ?? null, y2: draft.y2 ?? null },
                size,
                image.pixelSpacingMm,
              )}
            </strong>
          )}
          <label>
            {tool === 'note' ? 'Note' : 'Label (optional)'}
            <input
              value={text}
              autoFocus
              required={tool === 'note'}
              maxLength={500}
              onChange={(event) => setText(event.target.value)}
            />
          </label>
          <button className="primary-button" disabled={add.isPending}>
            Save
          </button>
          <button type="button" className="secondary-button" onClick={() => setDraft(null)}>
            Cancel
          </button>
          {add.isError && <p className="error">{problem(add.error, 'Unable to save the mark.')}</p>}
        </form>
      )}
      {!image.pixelSpacingMm && (
        <p className="muted">
          Measurements show pixels; set the pixel size in Edit details to show millimetres.
        </p>
      )}
      {notes && (
        <section className="xray-tooth-notes" aria-label="Tooth notes">
          <h4>Chart notes on these teeth</h4>
          {chart.isPending ? (
            <p role="status">Loading chart notes…</p>
          ) : !toothNotes.length ? (
            <p className="muted">
              No chart notes on {teethText(image.teeth)} yet.
              {notes.canWrite && image.teeth.length
                ? ' Use Tooth note to add one from this image.'
                : ''}
            </p>
          ) : (
            <ul className="record-list">
              {toothNotes.map((item) => (
                <li key={item.id}>
                  <div className="section-heading">
                    <strong>
                      <span
                        className="pin-dot"
                        style={{ background: conditionColor(item.condition) }}
                      />{' '}
                      #{item.toothNumber} {findingTitle(item.condition)}
                      {item.surfaces.length ? ` (${item.surfaces.join(', ')})` : ''}
                    </strong>
                    {onShowTooth && (
                      <button className="text-button" onClick={() => onShowTooth(item.toothNumber)}>
                        Show on chart
                      </button>
                    )}
                  </div>
                  {item.note && <p className="record-text">{item.note}</p>}
                  <p className="record-reference">
                    {item.author} · {practiceDate(item.recordedAt)}
                    {item.imageId === image.id
                      ? ' · from this X-ray'
                      : item.imageId
                        ? ' · from another X-ray'
                        : ''}
                  </p>
                </li>
              ))}
            </ul>
          )}
        </section>
      )}
      {!!shown.length && (
        <ol className="xray-mark-list">
          {shown.map((mark) => (
            <li key={mark.id}>
              <span>
                {mark.kind === 'measure'
                  ? `${measureLabel(mark, size, image.pixelSpacingMm)}${mark.text ? ` · ${mark.text}` : ''}`
                  : mark.text}
              </span>
              <small className="muted">
                {mark.author} · {practiceDate(mark.createdAt)}
              </small>
              {mark.mine && canMark && (
                <button
                  className="text-button"
                  onClick={() => removeMark.mutate(mark.id)}
                  disabled={removeMark.isPending}
                >
                  Remove
                </button>
              )}
            </li>
          ))}
        </ol>
      )}
    </section>
  );
}

function DetailsForm({ image, onDone }: { image: ClinicalImage; onDone: () => void }) {
  const queryClient = useQueryClient();
  const [kind, setKind] = useState<ImageKind>(image.kind);
  const [teeth, setTeeth] = useState(image.teeth.join(', '));
  const [notes, setNotes] = useState(image.notes ?? '');
  const [spacing, setSpacing] = useState(image.pixelSpacingMm?.toString() ?? '');
  const parsed = parseTeeth(teeth);
  const spacingValue = spacing.trim() ? Number(spacing) : null;
  const spacingOk = spacingValue === null || (spacingValue > 0 && spacingValue <= 1);
  const save = useMutation({
    mutationFn: () =>
      updateImage(image, {
        kind,
        teeth: parsed ?? [],
        takenAt: image.takenAt,
        notes: notes || null,
        pixelSpacingMm: spacingValue,
      }),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['images', image.patientId] });
      onDone();
    },
  });
  return (
    <form
      className="inline-form"
      onSubmit={(event) => {
        event.preventDefault();
        if (parsed && spacingOk) save.mutate();
      }}
    >
      <label>
        Type
        <select value={kind} onChange={(event) => setKind(event.target.value as ImageKind)}>
          {imageKinds.map((item) => (
            <option key={item}>{item}</option>
          ))}
        </select>
      </label>
      <label>
        Teeth shown
        <input
          value={teeth}
          onChange={(event) => setTeeth(event.target.value)}
          aria-invalid={!parsed}
        />
      </label>
      <label>
        Notes
        <input value={notes} maxLength={1000} onChange={(event) => setNotes(event.target.value)} />
      </label>
      <label>
        Pixel size (mm)
        <input
          value={spacing}
          inputMode="decimal"
          placeholder="e.g. 0.04"
          aria-invalid={!spacingOk}
          onChange={(event) => setSpacing(event.target.value)}
        />
      </label>
      <button className="primary-button" disabled={!parsed || !spacingOk || save.isPending}>
        Save
      </button>
      <button type="button" className="secondary-button" onClick={onDone}>
        Cancel
      </button>
      {save.isError && (
        <p className="error">{problem(save.error, 'Unable to save the details.')}</p>
      )}
    </form>
  );
}
