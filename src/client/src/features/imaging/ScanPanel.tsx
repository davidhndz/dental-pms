import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { MapPin, Presentation, Upload } from 'lucide-react';
import { lazy, Suspense, useEffect, useMemo, useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import {
  applicableSurfaces,
  conditionLabel,
  findingTitle,
  recordFinding,
  toothCondition,
  type ToothSurface,
} from '../clinical/chart-api';
import { PreparePresentation } from '../presentation/PreparePresentation';
import {
  createPlan,
  invalidateTreatment,
  listPlans,
  proposeItem,
  treatmentCatalog,
  treatmentKeys,
} from '../treatments/treatment-api';
import {
  createMarker,
  formatBytes,
  imagingKeys,
  listMarkers,
  listScans,
  uploadScan,
  type ScanMarker,
  type ScanSummary,
} from './imaging-api';
import { conditionColor, scanFormat } from './scan-math';
import type { Pick } from './scan-scene';
import { toothName } from './teeth';

const ScanViewer = lazy(() => import('./ScanViewer'));

export function ScanPanel({
  patientId,
  active,
  clinical,
}: {
  patientId: string;
  active: boolean;
  clinical: boolean;
}) {
  const scans = useQuery({
    queryKey: imagingKeys.scans(patientId),
    queryFn: ({ signal }) => listScans(patientId, signal),
  });
  const [chosen, setChosen] = useState<string>();
  const scan = scans.data?.find((item) => item.id === chosen) ?? scans.data?.[0];

  if (scans.isPending) return <p role="status">Loading scans…</p>;
  if (scans.isError)
    return (
      <p className="error" role="alert">
        Unable to load this patient&apos;s scans.
      </p>
    );

  return (
    <section className="surface form-surface scan-panel">
      <div className="section-heading">
        <h2>3D scan</h2>
        {scans.data.length > 1 && (
          <label className="inline-select">
            <span>Scan</span>
            <select value={scan?.id} onChange={(event) => setChosen(event.target.value)}>
              {scans.data.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.fileName}
                  {item.arch ? ` · ${item.arch}` : ''}
                </option>
              ))}
            </select>
          </label>
        )}
      </div>
      {scan ? (
        <ScanWorkspace
          key={scan.id}
          patientId={patientId}
          scan={scan}
          clinical={clinical && active}
        />
      ) : (
        <p className="muted">
          No intraoral scan yet. Upload an STL, PLY or OBJ file exported from the scanner.
        </p>
      )}
      {active && <UploadScan patientId={patientId} onUploaded={(id) => setChosen(id)} />}
    </section>
  );
}

function UploadScan({
  patientId,
  onUploaded,
}: {
  patientId: string;
  onUploaded: (id: string) => void;
}) {
  const queryClient = useQueryClient();
  const [file, setFile] = useState<File>();
  const [arch, setArch] = useState<'upper' | 'lower' | ''>('');
  const [inputKey, setInputKey] = useState(0);
  const upload = useMutation({
    mutationFn: (selected: File) => uploadScan(patientId, selected, arch),
    onSuccess: async (scan) => {
      setFile(undefined);
      setInputKey((key) => key + 1);
      await queryClient.invalidateQueries({ queryKey: imagingKeys.scans(patientId) });
      onUploaded(scan.id);
    },
  });
  const supported = file ? scanFormat(file.name) !== null : true;

  return (
    <form
      className="scan-upload"
      aria-label="Upload scan"
      onSubmit={(event) => {
        event.preventDefault();
        if (file && supported) upload.mutate(file);
      }}
    >
      <label className="field">
        <span>Scan file (STL, PLY or OBJ, up to 50 MB)</span>
        <input
          key={inputKey}
          type="file"
          accept=".stl,.ply,.obj"
          onChange={(event) => setFile(event.target.files?.[0])}
        />
      </label>
      <label className="field">
        <span>Arch</span>
        <select value={arch} onChange={(event) => setArch(event.target.value as typeof arch)}>
          <option value="">Not specified</option>
          <option value="upper">Upper</option>
          <option value="lower">Lower</option>
        </select>
      </label>
      <button
        className="secondary-button"
        disabled={!file || !supported || upload.isPending}
        aria-busy={upload.isPending}
      >
        <Upload size={16} aria-hidden="true" /> {upload.isPending ? 'Uploading…' : 'Upload scan'}
      </button>
      {!supported && (
        <p className="error" role="alert">
          Choose an .stl, .ply or .obj file.
        </p>
      )}
      {upload.isError && (
        <p className="error" role="alert">
          {upload.error instanceof ApiError ? upload.error.message : 'Unable to upload the scan.'}
        </p>
      )}
    </form>
  );
}

function ScanWorkspace({
  patientId,
  scan,
  clinical,
}: {
  patientId: string;
  scan: ScanSummary;
  clinical: boolean;
}) {
  const markers = useQuery({
    queryKey: imagingKeys.markers(scan.id),
    queryFn: ({ signal }) => listMarkers(scan.id, signal),
  });
  const plans = useQuery({
    queryKey: treatmentKeys.plans(patientId),
    queryFn: ({ signal }) => listPlans(patientId, signal),
  });
  const [marking, setMarking] = useState(false);
  const [pick, setPick] = useState<Pick>();
  const [focus, setFocus] = useState<string | null>(null);
  const [preparing, setPreparing] = useState(false);
  const [formTooth, setFormTooth] = useState<number>();
  const format = scanFormat(scan.fileName) ?? (scan.format.toLowerCase() as 'stl' | 'ply' | 'obj');

  const treatmentsByFinding = useMemo(() => {
    const map = new Map<string, string[]>();
    for (const plan of plans.data ?? [])
      for (const item of plan.items)
        if (item.findingId && item.status !== 'Cancelled' && item.status !== 'Declined')
          map.set(item.findingId, [...(map.get(item.findingId) ?? []), item.procedureName]);
    return map;
  }, [plans.data]);

  const viewerMarkers = useMemo(
    () =>
      (markers.data ?? []).map((marker) => ({
        id: marker.id,
        point: marker.point,
        normal: marker.normal,
        condition: marker.condition,
        label: String(marker.toothNumber),
        title: `Tooth ${marker.toothNumber}: ${findingTitle(marker.condition)}`,
      })),
    [markers.data],
  );
  const focusedTooth = markers.data?.find((marker) => marker.id === focus)?.toothNumber ?? null;
  const highlightTooth = pick ? (formTooth ?? null) : focusedTooth;

  return (
    <div className="scan-layout">
      <div className="scan-main">
        <Suspense
          fallback={
            <div className="scan-viewer scan-loading" role="status">
              Loading 3D viewer…
            </div>
          }
        >
          <ScanViewer
            scanId={scan.id}
            format={format}
            sizeBytes={scan.sizeBytes}
            markers={viewerMarkers}
            hasToothMap={!!scan.hasToothMap}
            highlightTooth={highlightTooth}
            marking={marking}
            focusId={focus}
            onPick={(next) => setPick(next)}
            onMarkerSelect={(id) => setFocus(id)}
          />
        </Suspense>
        <p className="muted scan-caption">
          {scan.fileName} · {formatBytes(scan.sizeBytes)}
          {scan.arch ? ` · ${scan.arch} arch` : ''}
        </p>
      </div>
      <aside className="scan-side" aria-label="Notes and findings on this scan">
        {clinical && (
          <div className="inline-actions">
            <button
              type="button"
              className={marking ? 'primary-button' : 'secondary-button'}
              aria-pressed={marking}
              onClick={() => {
                setMarking(!marking);
                setPick(undefined);
                setFormTooth(undefined);
              }}
            >
              <MapPin size={16} aria-hidden="true" /> {marking ? 'Done' : 'Add note'}
            </button>
            <button
              type="button"
              className="secondary-button"
              onClick={() => setPreparing(true)}
              disabled={preparing}
            >
              <Presentation size={16} aria-hidden="true" /> Prepare presentation
            </button>
          </div>
        )}
        {pick && clinical && (
          <MarkFinding
            patientId={patientId}
            scanId={scan.id}
            pick={pick}
            onTooth={setFormTooth}
            onDone={(marker) => {
              setPick(undefined);
              setFormTooth(undefined);
              setMarking(false);
              if (marker) setFocus(marker.id);
            }}
          />
        )}
        <h3>Notes and findings</h3>
        {markers.isPending && <p role="status">Loading pins…</p>}
        {markers.isError && (
          <p className="error" role="alert">
            Unable to load the pins on this scan.
          </p>
        )}
        {markers.data?.length === 0 && (
          <p className="muted">
            {clinical
              ? 'Nothing pinned yet. Press Add note, then click a tooth on the scan.'
              : 'No notes or findings are pinned to this scan.'}
          </p>
        )}
        <ul className="pin-list">
          {markers.data?.map((marker) => (
            <li key={marker.id}>
              <button
                type="button"
                className="pin-row"
                aria-pressed={focus === marker.id}
                onClick={() => setFocus(focus === marker.id ? null : marker.id)}
              >
                <span
                  className="pin-dot"
                  style={{ background: conditionColor(marker.condition) }}
                />
                <span>
                  <strong>
                    Tooth {marker.toothNumber} · {findingTitle(marker.condition)}
                  </strong>
                  <small>{toothName(marker.toothNumber)}</small>
                  {marker.note && <span className="pin-note">{marker.note}</span>}
                  {!!marker.surfaces.length && <small>{marker.surfaces.join(', ')}</small>}
                  {(marker.condition || treatmentsByFinding.has(marker.findingId)) && (
                    <small className="pin-treatment">
                      {treatmentsByFinding.get(marker.findingId)?.join(', ') ??
                        'No treatment proposed'}
                    </small>
                  )}
                </span>
              </button>
            </li>
          ))}
        </ul>
        {focus && (
          <button type="button" className="text-button" onClick={() => setFocus(null)}>
            Show the whole scan
          </button>
        )}
      </aside>
      {preparing && clinical && (
        <div className="scan-prepare">
          <PreparePresentation
            patientId={patientId}
            scanId={scan.id}
            onClose={() => setPreparing(false)}
          />
        </div>
      )}
    </div>
  );
}

function MarkFinding({
  patientId,
  scanId,
  pick,
  onTooth,
  onDone,
}: {
  patientId: string;
  scanId: string;
  pick: Pick;
  onTooth: (tooth: number | undefined) => void;
  onDone: (marker?: ScanMarker) => void;
}) {
  const queryClient = useQueryClient();
  const catalog = useQuery({
    queryKey: ['treatment-catalog'],
    queryFn: ({ signal }) => treatmentCatalog(signal),
  });
  // On a labelled scan the click itself says which tooth it is; 0 means the click landed on gum.
  const mapped = pick.tooth !== null;
  const [tooth, setToothState] = useState<number | undefined>(pick.tooth || undefined);
  const [seenPick, setSeenPick] = useState(pick);
  // Optional: most notes are just what the doctor sees, such as wear to watch at the next recall.
  const [condition, setCondition] = useState<(typeof toothCondition.options)[number] | null>(null);
  const [surfaces, setSurfaces] = useState<ToothSurface[]>([]);
  const [note, setNote] = useState('');
  const [procedure, setProcedure] = useState('');

  function setTooth(next: number | undefined) {
    setToothState(next);
    setSurfaces((current) =>
      next ? current.filter((item) => applicableSurfaces(next).includes(item)) : [],
    );
  }

  if (pick !== seenPick) {
    setSeenPick(pick);
    if (mapped) setTooth(pick.tooth || undefined);
  }
  // The workspace highlights the chosen tooth on the scan.
  useEffect(() => onTooth(tooth), [tooth, onTooth]);

  const save = useMutation({
    mutationFn: async () => {
      if (!tooth) throw new Error('Choose the tooth number.');
      const finding = await recordFinding(patientId, {
        toothNumber: tooth,
        condition,
        // A crown or missing tooth covers the whole tooth, so the chart takes no surfaces for it.
        surfaces: condition === 'Crown' || condition === 'Missing' ? [] : surfaces,
        note: note.trim() || null,
        resolved: false,
      });
      const marker = await createMarker(scanId, {
        findingId: finding.id,
        point: pick.point,
        normal: pick.normal,
      });
      if (procedure) {
        const plans = await queryClient.fetchQuery({
          queryKey: treatmentKeys.plans(patientId),
          queryFn: ({ signal }) => listPlans(patientId, signal),
        });
        const plan =
          plans.find((item) => item.name === 'Chairside plan') ??
          (await createPlan(patientId, 'Chairside plan'));
        await proposeItem(plan.id, {
          catalogId: procedure,
          toothNumber: tooth,
          surfaces,
          findingId: finding.id,
        });
      }
      return marker;
    },
    onSuccess: async (marker) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: imagingKeys.markers(scanId) }),
        invalidateTreatment(queryClient, patientId),
      ]);
      onDone(marker);
    },
  });

  const allowed = tooth ? applicableSurfaces(tooth) : [];
  const chosenProcedure = catalog.data?.find((item) => item.id === procedure);
  const needsSurface = !!chosenProcedure?.requiresSurface && surfaces.length === 0;
  const hasContent = !!condition || note.trim().length > 0;
  const canSave = !!tooth && hasContent && !needsSurface;

  function submit(event: FormEvent) {
    event.preventDefault();
    if (canSave) save.mutate();
  }

  return (
    <form
      className="sub-form mark-finding"
      aria-label="Note on the selected tooth"
      onSubmit={submit}
    >
      <h3>{mapped && tooth ? `Tooth ${tooth}` : 'New note at this spot'}</h3>
      {mapped && tooth && (
        <div className="picked-tooth" aria-live="polite">
          <span>{toothName(tooth)}</span>
          <small className="muted">Click another tooth on the scan to change it.</small>
        </div>
      )}
      {mapped && !tooth && (
        <p className="muted" role="status">
          That spot is gum. Click a tooth on the scan, or choose one below.
        </p>
      )}
      {!(mapped && tooth) && (
        <label className="field">
          <span>Tooth (universal)</span>
          <select
            value={tooth ?? ''}
            onChange={(event) => setTooth(Number(event.target.value) || undefined)}
            required
          >
            <option value="">Choose…</option>
            {Array.from({ length: 32 }, (_, index) => index + 1).map((number) => (
              <option key={number} value={number}>
                {number} ({number <= 16 ? 'upper' : 'lower'})
              </option>
            ))}
          </select>
        </label>
      )}
      <label className="field">
        <span>Note</span>
        <textarea
          rows={4}
          maxLength={1000}
          value={note}
          placeholder="What you see on this tooth, for example significant wear on the cusps, watch at the next recall."
          onChange={(event) => setNote(event.target.value)}
        />
      </label>
      <fieldset className="choice-pills">
        <legend>Flag a condition (optional)</legend>
        {[null, ...toothCondition.options].map((option) => (
          <label key={option ?? 'none'} className="choice-pill">
            <input
              type="radio"
              name="condition"
              checked={condition === option}
              onChange={() => setCondition(option)}
            />
            <span>{option ? conditionLabel[option] : 'None'}</span>
          </label>
        ))}
      </fieldset>
      {tooth && (
        <fieldset className="surface-picks">
          <legend>Surfaces (optional)</legend>
          {allowed.map((surface) => (
            <label key={surface} className="checkbox">
              <input
                type="checkbox"
                checked={surfaces.includes(surface)}
                onChange={(event) =>
                  setSurfaces((current) =>
                    event.target.checked
                      ? [...current, surface]
                      : current.filter((item) => item !== surface),
                  )
                }
              />
              {surface}
            </label>
          ))}
        </fieldset>
      )}
      <label className="field">
        <span>Propose treatment (optional)</span>
        <select value={procedure} onChange={(event) => setProcedure(event.target.value)}>
          <option value="">No treatment yet</option>
          {catalog.data?.map((item) => (
            <option key={item.id} value={item.id}>
              {item.name} · ${item.fee}
            </option>
          ))}
        </select>
      </label>
      {needsSurface && <p className="error">This treatment needs at least one surface.</p>}
      {tooth && !hasContent && <p className="muted">Write a note or flag a condition to save.</p>}
      <div className="inline-actions">
        <button
          className="primary-button"
          disabled={!canSave || save.isPending}
          aria-busy={save.isPending}
        >
          {save.isPending ? 'Saving…' : 'Save note'}
        </button>
        <button type="button" className="secondary-button" onClick={() => onDone()}>
          Cancel
        </button>
      </div>
      {save.isError && (
        <p className="error" role="alert">
          {save.error instanceof ApiError || save.error instanceof Error
            ? save.error.message
            : 'Unable to save the note.'}
        </p>
      )}
    </form>
  );
}
