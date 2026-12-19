import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Upload } from 'lucide-react';
import { useMemo, useState } from 'react';
import { ApiError } from '../../lib/http';
import { findingTitle } from '../clinical/chart-api';
import type { TreatmentPlan } from '../treatments/treatment-api';
import { imagingKeys, uploadScan, type ScanMarker } from './imaging-api';
import { conditionColor, scanFormat } from './scan-math';
import { toothLabel, toothName } from './teeth';

export function UploadScan({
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

/** Every note and finding pinned to one scan, with the treatment proposed for each. */
export function PinList({
  markers,
  plans,
  focus,
  emptyText,
  onSelect,
  onShowAll,
}: {
  markers: { data?: ScanMarker[]; isPending: boolean; isError: boolean };
  plans?: TreatmentPlan[];
  focus: string | null;
  emptyText: string;
  onSelect: (marker: ScanMarker) => void;
  onShowAll: () => void;
}) {
  const treatmentsByFinding = useMemo(() => {
    const map = new Map<string, string[]>();
    for (const plan of plans ?? [])
      for (const item of plan.items)
        if (item.findingId && item.status !== 'Cancelled' && item.status !== 'Declined')
          map.set(item.findingId, [...(map.get(item.findingId) ?? []), item.procedureName]);
    return map;
  }, [plans]);

  return (
    <div className="scan-pins">
      <h3>Pinned on this scan</h3>
      {markers.isPending && <p role="status">Loading pins…</p>}
      {markers.isError && (
        <p className="error" role="alert">
          Unable to load the pins on this scan.
        </p>
      )}
      {markers.data?.length === 0 && <p className="muted">{emptyText}</p>}
      <ul className="pin-list">
        {markers.data?.map((marker) => (
          <li key={marker.id}>
            <button
              type="button"
              className="pin-row"
              aria-pressed={focus === marker.id}
              onClick={() => onSelect(marker)}
            >
              <span className="pin-dot" style={{ background: conditionColor(marker.condition) }} />
              <span>
                <strong>
                  Tooth {toothLabel(marker.toothNumber)} · {findingTitle(marker.condition)}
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
        <button type="button" className="text-button" onClick={onShowAll}>
          Show the whole scan
        </button>
      )}
    </div>
  );
}
