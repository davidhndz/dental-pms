import { useQuery } from '@tanstack/react-query';
import { RotateCcw, Rotate3d } from 'lucide-react';
import { useEffect, useImperativeHandle, useRef, useState, type Ref } from 'react';
import {
  formatBytes,
  imagingKeys,
  scanBytes,
  scanToothMap,
  toothMapAt,
  type Vector3Tuple,
} from './imaging-api';
import { conditionColor, type ConditionName } from './scan-math';
import { createScanScene, type Pick, type ScanScene } from './scan-scene';

export type ViewerMarker = {
  id: string;
  point: Vector3Tuple;
  normal: Vector3Tuple;
  condition: ConditionName | null;
  label: string;
  title: string;
};

/** What the page can ask of a loaded scan. */
export type ScanViewerHandle = {
  toothAnchor(tooth: number): { point: Vector3Tuple; normal: Vector3Tuple } | null;
};

export type ScanViewerProps = {
  ref?: Ref<ScanViewerHandle>;
  scanId: string;
  /** Where to load the file from, when it isn't a filed scan (the scan inbox's preview). */
  bytesUrl?: string;
  format: 'stl' | 'ply' | 'obj';
  sizeBytes: number;
  markers: ViewerMarker[];
  /** The scan is labelled: load its tooth map so a click picks a whole tooth. */
  hasToothMap?: boolean;
  /** The Universal tooth to colour, on a labelled scan. */
  highlightTooth?: number | null;
  /** Colours per Universal tooth, on a labelled scan, such as the condition charted on it. */
  tints?: ReadonlyMap<number, string>;
  /** Turns the camera to this tooth each time a new object is passed, on a labelled scan. */
  focusTooth?: { tooth: number } | null;
  /** Show these tooth labels instead of the record's, such as the AI model's or the expert reference. */
  teethUrl?: string | null;
  /** Each tooth in its own colour, for comparing labellings. */
  colorByTooth?: boolean;
  /** Called once the tooth map is applied, with whether clicks now choose whole teeth. */
  onMapped?: (mapped: boolean) => void;
  marking?: boolean;
  focusId?: string | null;
  autoRotate?: boolean;
  className?: string;
  onPick?: (pick: Pick) => void;
  onMarkerSelect?: (id: string) => void;
};

/** A lazily loaded 3D view of one scan. three.js lives only in this chunk. */
const NO_TINTS: ReadonlyMap<number, string> = new Map();

export default function ScanViewer({
  ref,
  scanId,
  bytesUrl,
  format,
  sizeBytes,
  markers,
  hasToothMap = false,
  highlightTooth = null,
  tints = NO_TINTS,
  focusTooth = null,
  onMapped,
  teethUrl = null,
  colorByTooth = false,
  marking = false,
  focusId = null,
  autoRotate = false,
  className,
  onPick,
  onMarkerSelect,
}: ScanViewerProps) {
  const stage = useRef<HTMLDivElement>(null);
  const scene = useRef<ScanScene | undefined>(undefined);
  const labels = useRef(new Map<string, HTMLButtonElement>());
  const [problem, setProblem] = useState<string>();
  const [triangles, setTriangles] = useState<number>();
  const [mapped, setMapped] = useState(false);
  const [webgl] = useState(hasWebGL);
  const handlers = useRef({ onPick, onMarkerSelect, onMapped });
  useEffect(() => {
    handlers.current = { onPick, onMarkerSelect, onMapped };
  }, [onPick, onMarkerSelect, onMapped]);
  useImperativeHandle(
    ref,
    () => ({
      toothAnchor: (tooth) => (mapped ? (scene.current?.toothAnchor(tooth) ?? null) : null),
    }),
    [mapped],
  );

  const bytes = useQuery({
    queryKey: imagingKeys.bytes(scanId),
    queryFn: ({ signal }) => scanBytes(scanId, signal, bytesUrl),
    staleTime: Infinity,
    gcTime: 5 * 60_000,
  });

  const ai = !!teethUrl;
  const teeth = useQuery({
    queryKey: teethUrl ? imagingKeys.teethAt(teethUrl) : imagingKeys.teeth(scanId),
    queryFn: ({ signal }) =>
      teethUrl ? toothMapAt(teethUrl, signal) : scanToothMap(scanId, signal),
    enabled: ai || hasToothMap,
    staleTime: Infinity,
    gcTime: 5 * 60_000,
  });

  useEffect(() => {
    const container = stage.current;
    if (!container || !webgl) return;
    const created = createScanScene(container);
    scene.current = created;
    created.onPick((pick) => handlers.current.onPick?.(pick));
    created.onMarkerClick((id) => handlers.current.onMarkerSelect?.(id));
    created.onFrame((positions) => {
      for (const position of positions) {
        const element = labels.current.get(position.id);
        if (!element) continue;
        element.style.transform = `translate(${position.x}px, ${position.y}px) translate(-50%, -100%)`;
        element.style.opacity = position.visible ? '1' : '0';
        element.style.pointerEvents = position.visible ? 'auto' : 'none';
      }
    });
    return () => {
      created.dispose();
      scene.current = undefined;
    };
  }, [webgl]);

  useEffect(() => {
    if (!bytes.data || !scene.current) return;
    try {
      setTriangles(scene.current.load(bytes.data, format).triangles);
      setProblem(undefined);
    } catch {
      setProblem('This file could not be read as a 3D scan.');
    }
  }, [bytes.data, format]);

  useEffect(() => {
    scene.current?.setMarkers(
      markers.map((marker) => ({
        id: marker.id,
        point: marker.point,
        normal: marker.normal,
        color: conditionColor(marker.condition),
      })),
    );
  }, [markers, triangles]);

  useEffect(() => {
    if (triangles === undefined || !scene.current) return;
    const fits = scene.current.setToothMap(teeth.data ?? null);
    setMapped(fits);
    if (teeth.data || !(ai || hasToothMap) || teeth.isError) handlers.current.onMapped?.(fits);
  }, [teeth.data, teeth.isError, hasToothMap, ai, triangles]);

  useEffect(() => {
    scene.current?.setColorByTooth(colorByTooth);
  }, [colorByTooth, teeth.data, triangles]);

  useEffect(() => {
    if (mapped) scene.current?.highlightTooth(highlightTooth);
  }, [highlightTooth, mapped]);
  useEffect(() => {
    if (mapped) scene.current?.setToothTints(tints);
  }, [tints, mapped]);
  useEffect(() => {
    if (mapped && focusTooth) scene.current?.focusTooth(focusTooth.tooth);
  }, [focusTooth, mapped]);

  useEffect(() => scene.current?.setMarking(marking), [marking]);
  useEffect(() => scene.current?.setAutoRotate(autoRotate), [autoRotate, triangles]);
  useEffect(() => {
    if (triangles !== undefined) scene.current?.focus(focusId);
  }, [focusId, triangles]);

  return (
    <div className={`scan-viewer ${className ?? ''}`}>
      <div
        ref={stage}
        className="scan-stage"
        data-marking={marking || undefined}
        data-teeth={mapped || undefined}
      >
        {markers.map((marker) => (
          <button
            key={marker.id}
            type="button"
            className="scan-pin-label"
            data-focused={marker.id === focusId || undefined}
            style={{ borderColor: conditionColor(marker.condition), opacity: 0 }}
            title={marker.title}
            aria-label={marker.title}
            ref={(element) => {
              if (element) labels.current.set(marker.id, element);
              else labels.current.delete(marker.id);
            }}
            onClick={() => onMarkerSelect?.(marker.id)}
          >
            {marker.label}
          </button>
        ))}
        {(bytes.isPending || (bytes.data && triangles === undefined && !problem)) && (
          <p className="scan-status" role="status">
            Loading scan ({formatBytes(sizeBytes)})…
          </p>
        )}
        {(bytes.isError || problem || !webgl) && (
          <p className="scan-status error" role="alert">
            {!webgl
              ? 'This browser cannot show 3D graphics (WebGL is off).'
              : (problem ?? 'Unable to download the scan.')}
          </p>
        )}
        {(marking || mapped) && triangles !== undefined && (
          <p className="scan-hint">
            {mapped ? 'Click a tooth to select it.' : 'Click the tooth surface to pin the note.'}
          </p>
        )}
      </div>
      <div className="scan-toolbar" role="toolbar" aria-label="3D view">
        <button
          type="button"
          className="icon-text-button"
          onClick={() => scene.current?.resetView()}
        >
          <RotateCcw size={16} aria-hidden="true" /> Reset view
        </button>
        <button type="button" className="icon-text-button" onClick={() => scene.current?.turn()}>
          <Rotate3d size={16} aria-hidden="true" /> Turn 90°
        </button>
        {triangles !== undefined && (
          <span className="muted scan-meta">
            {triangles.toLocaleString()} triangles · drag to turn, scroll to zoom
          </span>
        )}
      </div>
    </div>
  );
}

function hasWebGL() {
  try {
    return !!document.createElement('canvas').getContext('webgl2');
  } catch {
    return false;
  }
}
