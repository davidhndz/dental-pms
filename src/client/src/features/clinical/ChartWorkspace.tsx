import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { MapPin, Presentation } from 'lucide-react';
import { lazy, Suspense, useCallback, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router';
import { ApiError } from '../../lib/http';
import {
  formatBytes,
  imagingKeys,
  listMarkers,
  listScans,
  type ScanMarker,
} from '../imaging/imaging-api';
import { PinList, UploadScan } from '../imaging/ScanPanel';
import type { ScanViewerHandle } from '../imaging/ScanViewer';
import { conditionColor, scanFormat } from '../imaging/scan-math';
import type { Pick } from '../imaging/scan-scene';
import { dentitionFor, toothLabel, toothName, type Dentition } from '../imaging/teeth';
import { PreparePresentation } from '../presentation/PreparePresentation';
import { listPlans, treatmentKeys } from '../treatments/treatment-api';
import {
  chartFlagsKey,
  chartHistory,
  findingTitle,
  loadChartFlags,
  recordExam,
  type Chart,
  type Finding,
  type ToothSurface,
} from './chart-api';
import { Odontogram, type ToothState } from './Odontogram';
import { marksFor } from './tooth-drawing';
import { ToothNoteForm, type NotePin } from './ToothNoteForm';
import { XrayPanel } from '../imaging/XrayPanel';
import SegmentationPanel, { type LabelView } from '../imaging/SegmentationPanel';
import type { ClinicalImage } from '../imaging/image-api';
import { practiceDate, practiceDateTime } from '../../lib/practice-time';

const ScanViewer = lazy(() => import('../imaging/ScanViewer'));

/** A tooth, and optionally the finding on it, to start a treatment proposal from. */
export type ChartTreatment = { tooth: number; findingId?: string; surfaces?: ToothSurface[] };

/**
 * One chart, two views. The odontogram and the patient's 3D scan share the selected tooth: choosing it on either one
 * highlights it on both, and every note on a tooth is written with the same form and kept in the same record.
 */
export function ChartWorkspace({
  patientId,
  birthDate,
  active,
  clinical,
  propose,
}: {
  patientId: string;
  birthDate?: string;
  active: boolean;
  clinical: boolean;
  propose: (source: ChartTreatment) => void;
}) {
  const queryClient = useQueryClient();
  const scans = useQuery({
    queryKey: imagingKeys.scans(patientId),
    queryFn: ({ signal }) => listScans(patientId, signal),
  });
  const [chosen, setChosen] = useState<string>();
  const scan = scans.data?.find((item) => item.id === chosen) ?? scans.data?.[0];
  // An X-ray's "show on chart" opens the chart with ?tooth=, already selected and in view on the scan.
  const [params] = useSearchParams();
  const linked = Number(params.get('tooth')) || undefined;
  const [tooth, setTooth] = useState<number | undefined>(linked);
  const [dentition, setDentition] = useState<Dentition>(() => dentitionFor(birthDate));
  const [editor, setEditor] = useState<Finding | 'new' | null>(null);
  const [lastPick, setLastPick] = useState<Pick>();
  const [gum, setGum] = useState(false);
  const [flyTo, setFlyTo] = useState<{ tooth: number } | undefined>(
    linked ? { tooth: linked } : undefined,
  );
  const [focus, setFocus] = useState<string | null>(null);
  const [mapped, setMapped] = useState(false);
  const [preparing, setPreparing] = useState(false);
  // Demo branch: which tooth labels the scan shows while comparing the AI model with the expert.
  const [labelView, setLabelView] = useState<LabelView>(null);
  const viewer = useRef<ScanViewerHandle>(null);

  const chart = useQuery({
    queryKey: ['chart', patientId, tooth ?? 'all'],
    queryFn: ({ signal }) => chartHistory(patientId, tooth, signal),
    placeholderData: keepPreviousData,
    enabled: clinical,
  });
  const flags = useQuery({
    queryKey: chartFlagsKey,
    queryFn: ({ signal }) => loadChartFlags(signal),
    enabled: clinical,
    staleTime: 5 * 60_000,
  });
  const markers = useQuery({
    queryKey: imagingKeys.markers(scan?.id ?? 'none'),
    queryFn: ({ signal }) => listMarkers(scan?.id ?? '', signal),
    enabled: !!scan,
  });
  const exam = useMutation({
    mutationFn: (number: number) => recordExam(patientId, number),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['chart', patientId] }),
  });

  function choose(number: number, from: 'chart' | 'scan') {
    setTooth(number);
    setGum(false);
    exam.reset();
    if (editor && editor !== 'new') setEditor(null);
    if (from === 'chart') {
      setLastPick(undefined);
      setFocus(null);
      setFlyTo({ tooth: number });
    }
  }

  const onPick = useCallback(
    (pick: Pick) => {
      setLastPick(pick);
      if (pick.tooth === 0) {
        setGum(true);
        return;
      }
      if (pick.tooth) {
        setTooth(pick.tooth);
        setGum(false);
        exam.reset();
        setEditor((current) => (current && current !== 'new' ? null : current));
      }
    },
    [exam],
  );

  function onMarker(id: string) {
    setFocus(id);
    const marker = markers.data?.find((item) => item.id === id);
    if (marker) {
      setTooth(marker.toothNumber);
      setGum(false);
      setEditor(null);
    }
  }

  /** A new note goes where the doctor clicked on the scan, or on top of the tooth when the scan is labelled. */
  function pinFor(number: number): NotePin | null {
    if (!scan) return null;
    if (lastPick && (mapped ? lastPick.tooth === number : true))
      return { scanId: scan.id, point: lastPick.point, normal: lastPick.normal };
    const anchor = viewer.current?.toothAnchor(number);
    return anchor ? { scanId: scan.id, ...anchor } : null;
  }

  const current = chart.data?.current;
  const tints = useMemo(() => {
    const map = new Map<number, string>();
    for (const item of current ?? [])
      if (!map.has(item.toothNumber) || item.condition)
        map.set(item.toothNumber, conditionColor(item.condition));
    return map;
  }, [current]);
  const viewerMarkers = useMemo(
    () =>
      (markers.data ?? []).map((marker) => ({
        id: marker.id,
        point: marker.point,
        normal: marker.normal,
        condition: marker.condition,
        label: toothLabel(marker.toothNumber),
        title: `Tooth ${toothLabel(marker.toothNumber)}: ${findingTitle(marker.condition)}`,
      })),
    [markers.data],
  );

  if (scans.isPending) return <p role="status">Loading chart…</p>;
  if (scans.isError)
    return (
      <p className="error" role="alert">
        Unable to load this patient&apos;s scans.
      </p>
    );

  const placingPin = editor === 'new' && !!scan && !mapped;
  const format = scan
    ? (scanFormat(scan.fileName) ?? (scan.format.toLowerCase() as 'stl' | 'ply' | 'obj'))
    : 'stl';

  return (
    <section className="surface form-surface chart-workspace">
      <div className="section-heading">
        <h2>{clinical ? 'Chart' : '3D scan'}</h2>
        {scans.data.length > 1 && (
          <label className="inline-select">
            <span>Scan</span>
            <select
              value={scan?.id}
              onChange={(event) => {
                setChosen(event.target.value);
                setLabelView(null);
                setLastPick(undefined);
                setFocus(null);
              }}
            >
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
      {clinical && chart.isError && (
        <p className="error" role="alert">
          Unable to load the dental chart.{' '}
          <button className="text-button" onClick={() => void chart.refetch()}>
            Try again
          </button>
        </p>
      )}
      {clinical && chart.data && (
        <Odontogram
          teeth={toothStates(chart.data)}
          selected={tooth}
          dentition={dentition}
          onDentition={setDentition}
          onSelect={(number) => choose(number, 'chart')}
        />
      )}
      <div className={scan ? 'chart-layout' : 'chart-layout no-scan'}>
        {scan && (
          <div className="scan-main">
            <Suspense
              fallback={
                <div className="scan-viewer scan-loading" role="status">
                  Loading 3D viewer…
                </div>
              }
            >
              <ScanViewer
                key={scan.id}
                ref={viewer}
                scanId={scan.id}
                format={format}
                sizeBytes={scan.sizeBytes}
                markers={viewerMarkers}
                hasToothMap={!!scan.hasToothMap}
                teethUrl={
                  labelView === 'ai'
                    ? `/api/v1/scans/${scan.id}/segmentation/teeth`
                    : labelView === 'expert'
                      ? `/api/v1/scans/${scan.id}/segmentation/reference`
                      : null
                }
                colorByTooth={labelView !== null}
                highlightTooth={tooth ?? null}
                tints={tints}
                focusTooth={flyTo ?? null}
                marking={placingPin}
                focusId={focus}
                onPick={onPick}
                onMarkerSelect={onMarker}
                onMapped={setMapped}
              />
            </Suspense>
            <div className="scan-caption">
              <span className="muted">
                {scan.fileName} · {formatBytes(scan.sizeBytes)}
                {scan.arch ? ` · ${scan.arch} arch` : ''}
              </span>
              {clinical && active && (
                <button
                  type="button"
                  className="secondary-button"
                  onClick={() => setPreparing(true)}
                  disabled={preparing}
                >
                  <Presentation size={16} aria-hidden="true" /> Prepare presentation
                </button>
              )}
            </div>
            <SegmentationPanel key={scan.id} scan={scan} view={labelView} onView={setLabelView} />
          </div>
        )}
        <aside className="chart-side" aria-label="Selected tooth">
          {gum && (
            <p className="muted" role="status">
              That spot is gum. Click a tooth on the scan or the chart.
            </p>
          )}
          {clinical && chart.data && tooth ? (
            <ToothDetail
              patientId={patientId}
              tooth={tooth}
              chart={chart.data}
              loading={chart.isPlaceholderData}
              active={active}
              editor={editor}
              setEditor={(next) => {
                setEditor(next);
                if (next === 'new' && !mapped) setLastPick(undefined);
              }}
              flags={flags.data?.flags ?? []}
              pinFor={pinFor}
              placingPin={placingPin}
              pinPlaced={placingPin && !!lastPick}
              markers={markers.data ?? []}
              examining={exam.isPending}
              examError={exam.error}
              onExam={() => exam.mutate(tooth)}
              onSaved={(markerId) => {
                setEditor(null);
                setLastPick(undefined);
                if (markerId) setFocus(markerId);
              }}
              onShowPin={(id) => setFocus(id)}
              onChoose={(number) => choose(number, 'chart')}
              propose={propose}
            />
          ) : tooth ? (
            // Staff who can't read the chart still see this tooth's X-rays beside the 3D scan.
            <div className="tooth-detail">
              <h3>Tooth {toothLabel(tooth)}</h3>
              <XrayPanel
                key={tooth}
                patientId={patientId}
                tooth={tooth}
                active={active}
                canMark
                onShowTooth={(number) => choose(number, 'chart')}
              />
            </div>
          ) : (
            <p className="muted">
              {clinical
                ? `Choose a tooth on the chart${scan ? ' or click one on the scan' : ''} to see and add notes.`
                : 'Click a tooth on the scan to see its X-rays.'}
            </p>
          )}
          {scan && (
            <ScanPins
              patientId={patientId}
              markers={markers}
              focus={focus}
              clinical={clinical}
              onSelect={(marker) => {
                if (focus === marker.id) {
                  setFocus(null);
                  return;
                }
                onMarker(marker.id);
              }}
              onShowAll={() => setFocus(null)}
            />
          )}
        </aside>
      </div>
      {!scan && (
        <p className="muted">
          No intraoral scan yet. Upload an STL, PLY or OBJ file exported from the scanner.
        </p>
      )}
      {active && (
        <UploadScan
          patientId={patientId}
          onUploaded={(id) => {
            setChosen(id);
            setLastPick(undefined);
          }}
        />
      )}
      {preparing && clinical && scan && (
        <div className="scan-prepare">
          <PreparePresentation
            patientId={patientId}
            scanId={scan.id}
            onClose={() => setPreparing(false)}
          />
        </div>
      )}
    </section>
  );
}

function toothStates(chart: Chart): ToothState[] {
  const examined = new Set(chart.examined.map((item) => item.number));
  const numbers = new Set([
    ...examined,
    ...chart.current.map((item) => item.toothNumber),
    ...chart.treatments.map((item) => item.number),
  ]);
  return [...numbers].map((number) => {
    const treatments = chart.treatments.filter((item) => item.number === number);
    return {
      number,
      examined: examined.has(number),
      findings: chart.current
        .filter((item) => item.toothNumber === number)
        .map((item) => findingTitle(item.condition)),
      planned: treatments
        .filter((item) => item.status !== 'Completed')
        .map((item) => item.procedureName),
      completed: treatments
        .filter((item) => item.status === 'Completed')
        .map((item) => item.procedureName),
      marks: marksFor(number, chart),
    };
  });
}

function ToothDetail({
  patientId,
  tooth,
  chart,
  loading,
  active,
  editor,
  setEditor,
  flags,
  pinFor,
  placingPin,
  pinPlaced,
  markers,
  examining,
  examError,
  onExam,
  onSaved,
  onShowPin,
  onChoose,
  propose,
}: {
  patientId: string;
  tooth: number;
  chart: Chart;
  loading: boolean;
  active: boolean;
  editor: Finding | 'new' | null;
  setEditor: (editor: Finding | 'new' | null) => void;
  flags: Parameters<typeof ToothNoteForm>[0]['flags'];
  pinFor: (tooth: number) => NotePin | null;
  placingPin: boolean;
  pinPlaced: boolean;
  markers: ScanMarker[];
  examining: boolean;
  examError: Error | null;
  onExam: () => void;
  onSaved: (markerId?: string) => void;
  onShowPin: (id: string) => void;
  onChoose: (tooth: number) => void;
  propose: (source: ChartTreatment) => void;
}) {
  const [cite, setCite] = useState<ClinicalImage | null>(null);
  const examinedAt = chart.examined.find((item) => item.number === tooth)?.examinedAt;
  const pinByFinding = new Map(markers.map((marker) => [marker.findingId, marker.id]));

  return (
    <div className="tooth-detail">
      <div className="section-heading">
        <div>
          <h3>Tooth {toothLabel(tooth)}</h3>
          <small className="muted">{toothName(tooth)}</small>
        </div>
        {active && !editor && (
          <div className="inline-actions">
            <button
              className="primary-button"
              onClick={() => {
                setCite(null);
                setEditor('new');
              }}
            >
              <MapPin size={16} aria-hidden="true" /> Add note
            </button>
            <button className="secondary-button" onClick={onExam} disabled={examining}>
              {examining ? 'Recording…' : 'Mark examined'}
            </button>
            <button className="secondary-button" onClick={() => propose({ tooth })}>
              Propose treatment
            </button>
          </div>
        )}
      </div>
      <p className="muted">
        {examinedAt
          ? `Last examined ${practiceDateTime(examinedAt)}`
          : 'No examination recorded for this tooth.'}
      </p>
      {examError && (
        <p className="error" role="alert">
          {examError instanceof ApiError ? examError.message : 'Unable to record the examination.'}
        </p>
      )}
      {editor && (
        <>
          {placingPin && (
            <p className="muted" role="status">
              {pinPlaced
                ? 'Pinned where you clicked. Click the scan again to move it.'
                : 'Click the scan to pin this note, or save it to the chart only.'}
            </p>
          )}
          {editor === 'new' && cite && (
            <p className="muted" role="status">
              From the {cite.kind.toLowerCase()} taken {practiceDate(cite.takenAt)}.
            </p>
          )}
          <ToothNoteForm
            key={editor === 'new' ? `new-${cite?.id ?? ''}` : editor.id}
            patientId={patientId}
            tooth={tooth}
            flags={flags}
            finding={editor === 'new' ? undefined : editor}
            pinFor={pinFor}
            imageId={editor === 'new' ? cite?.id : undefined}
            onDone={(saved) => {
              setCite(null);
              if (saved) onSaved(saved.markerId);
              else setEditor(null);
            }}
          />
        </>
      )}
      {loading ? (
        <p role="status">Loading tooth {toothLabel(tooth)}…</p>
      ) : (
        <>
          {!chart.history.length && <p className="muted">Nothing recorded on this tooth yet.</p>}
          <ul className="record-list">
            {chart.history.map((item) => {
              const pin = pinByFinding.get(item.id);
              return (
                <li key={item.id}>
                  <div className="section-heading">
                    <strong>
                      <span
                        className="pin-dot"
                        style={{ background: conditionColor(item.condition) }}
                      />{' '}
                      {findingTitle(item.condition)}
                    </strong>
                    <span className="record-reference">
                      {item.resolved ? 'Resolved' : item.current ? 'Current' : 'Superseded'}
                    </span>
                  </div>
                  {!!item.surfaces.length && <p>{item.surfaces.join(', ')}</p>}
                  {item.note && <p className="record-text">{item.note}</p>}
                  <p className="record-reference">
                    {item.author} · {practiceDateTime(item.recordedAt)}
                    {item.imageId && ' · from an X-ray'}
                  </p>
                  {(pin || (item.current && active && !editor)) && (
                    <div className="inline-actions">
                      {item.current && active && !editor && (
                        <>
                          <button className="secondary-button" onClick={() => setEditor(item)}>
                            Amend
                          </button>
                          <button
                            className="text-button"
                            onClick={() =>
                              propose({ tooth, findingId: item.id, surfaces: item.surfaces })
                            }
                          >
                            Propose from this
                          </button>
                        </>
                      )}
                      {pin && (
                        <button className="text-button" onClick={() => onShowPin(pin)}>
                          Show on scan
                        </button>
                      )}
                    </div>
                  )}
                </li>
              );
            })}
          </ul>
        </>
      )}
      <XrayPanel
        key={tooth}
        patientId={patientId}
        tooth={tooth}
        active={active}
        canMark
        notes={{ canWrite: active, pinFor }}
        onShowTooth={onChoose}
        onCite={
          active
            ? (image) => {
                setCite(image);
                setEditor('new');
              }
            : undefined
        }
      />
    </div>
  );
}

function ScanPins({
  patientId,
  markers,
  focus,
  clinical,
  onSelect,
  onShowAll,
}: {
  patientId: string;
  markers: { data?: ScanMarker[]; isPending: boolean; isError: boolean };
  focus: string | null;
  clinical: boolean;
  onSelect: (marker: ScanMarker) => void;
  onShowAll: () => void;
}) {
  const plans = useQuery({
    queryKey: treatmentKeys.plans(patientId),
    queryFn: ({ signal }) => listPlans(patientId, signal),
  });
  return (
    <PinList
      markers={markers}
      plans={plans.data}
      focus={focus}
      emptyText={
        clinical
          ? 'Nothing pinned yet. Choose a tooth, then press Add note.'
          : 'No notes or findings are pinned to this scan.'
      }
      onSelect={onSelect}
      onShowAll={onShowAll}
    />
  );
}
