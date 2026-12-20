import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { usd } from '../billing/ledger-api';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import { createMarker, type Vector3Tuple } from '../imaging/imaging-api';
import { toothLabel, toothName } from '../imaging/teeth';
import {
  createPlan,
  invalidateTreatment,
  listPlans,
  procedureSuggestions,
  proposeItem,
  treatmentCatalog,
  treatmentKeys,
  catalogKey,
} from '../treatments/treatment-api';
import {
  applicableSurfaces,
  conditionLabel,
  recordFinding,
  wholeTooth,
  type Finding,
  type ToothCondition,
  type ToothSurface,
} from './chart-api';

/** Where on a scan to pin a note, when there is a scan to pin it to. */
export type NotePin = { scanId: string; point: Vector3Tuple; normal: Vector3Tuple };
export type SavedNote = { finding: Finding; markerId?: string };

/**
 * The one form for writing about a tooth, from the chart or the 3D scan. The note comes first; a condition flag,
 * surfaces and a proposed treatment are optional. Amending a finding uses the same form, with an option to resolve it.
 */
export function ToothNoteForm({
  patientId,
  tooth,
  flags,
  finding,
  pinFor,
  imageId,
  imagePoint,
  onDone,
}: {
  patientId: string;
  /** The X-ray or photo this note was read from, when started from the image viewer. */
  imageId?: string;
  /** Where on the cited image the note is pinned (0–1 across and down). */
  imagePoint?: { x: number; y: number };
  tooth: number;
  flags: readonly ToothCondition[];
  finding?: Finding;
  /** Where to pin the note when it is saved, or null to keep it on the chart only. */
  pinFor?: (tooth: number) => NotePin | null;
  onDone: (saved?: SavedNote) => void;
}) {
  const queryClient = useQueryClient();
  const catalog = useQuery({
    queryKey: catalogKey(patientId),
    queryFn: ({ signal }) => treatmentCatalog(signal, patientId),
    enabled: !finding,
  });
  const [condition, setCondition] = useState<ToothCondition | null>(finding?.condition ?? null);
  const [surfaces, setSurfaces] = useState<ToothSurface[]>(finding?.surfaces ?? []);
  const [note, setNote] = useState(finding?.note ?? '');
  const [procedure, setProcedure] = useState('');
  const [resolved, setResolved] = useState(false);
  const [seenTooth, setSeenTooth] = useState(tooth);
  if (tooth !== seenTooth) {
    setSeenTooth(tooth);
    setSurfaces((current) => current.filter((item) => applicableSurfaces(tooth).includes(item)));
  }

  // The practice's quick flags, plus the finding's own condition when the practice no longer offers it.
  const options = [
    ...flags,
    ...(finding?.condition && !flags.includes(finding.condition) ? [finding.condition] : []),
  ];
  const whole = wholeTooth(condition);
  const chosenSurfaces = whole ? [] : surfaces;
  const suggestions = useQuery({
    queryKey: ['procedure-suggestions', patientId, condition, tooth, chosenSurfaces.join(',')],
    queryFn: ({ signal }) =>
      procedureSuggestions(patientId, condition ?? '', tooth, chosenSurfaces, signal),
    enabled: !finding && !!condition,
    staleTime: 60_000,
  });
  const chosenProcedure = catalog.data?.find((item) => item.id === procedure);
  const needsSurface = !!chosenProcedure?.requiresSurface && surfaces.length === 0;
  const hasContent = resolved || !!condition || note.trim().length > 0;
  const canSave = hasContent && !needsSurface;

  const save = useMutation({
    mutationFn: async (): Promise<SavedNote> => {
      const saved = await recordFinding(
        patientId,
        {
          toothNumber: tooth,
          condition: resolved && finding ? finding.condition : condition,
          surfaces: resolved && finding ? finding.surfaces : whole ? [] : surfaces,
          note: note.trim() || null,
          resolved,
          ...(imageId && !finding ? { imageId } : {}),
          ...(imageId && imagePoint && !finding
            ? { imageX: imagePoint.x, imageY: imagePoint.y }
            : {}),
        },
        finding?.id,
      );
      // An amended finding keeps the pins of the finding it replaces, so only a new note gets a pin.
      const pin = finding ? null : (pinFor?.(tooth) ?? null);
      const marker = pin
        ? await createMarker(pin.scanId, {
            findingId: saved.id,
            point: pin.point,
            normal: pin.normal,
          })
        : undefined;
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
          surfaces: whole ? [] : surfaces,
          findingId: saved.id,
        });
      }
      return { finding: saved, markerId: marker?.id };
    },
    onSuccess: async (saved) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['chart', patientId] }),
        queryClient.invalidateQueries({ queryKey: ['scan-markers'] }),
        invalidateTreatment(queryClient, patientId),
      ]);
      onDone(saved);
    },
  });

  function submit(event: FormEvent) {
    event.preventDefault();
    if (canSave) save.mutate();
  }

  return (
    <form
      className="sub-form mark-finding"
      aria-label={finding ? 'Amend the note on this tooth' : 'Note on the selected tooth'}
      onSubmit={submit}
    >
      <h3>
        {finding ? 'Amend' : 'New note on'} tooth {toothLabel(tooth)}
      </h3>
      <div className="picked-tooth" aria-live="polite">
        <span>{toothName(tooth)}</span>
        {!finding && (
          <small className="muted">
            {imagePoint
              ? 'Pick another tooth above to move it.'
              : 'Choose another tooth on the chart or the scan to move it.'}
          </small>
        )}
      </div>
      {finding && (
        <label className="checkbox">
          <input
            type="checkbox"
            checked={resolved}
            onChange={(event) => setResolved(event.target.checked)}
          />{' '}
          Resolve this {finding.condition ? 'finding' : 'note'}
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
      {!resolved && (
        <fieldset className="choice-pills">
          <legend>Flag a condition (optional)</legend>
          {[null, ...options].map((option) => (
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
      )}
      {!resolved && !whole && (
        <fieldset className="surface-picks">
          <legend>Surfaces (optional)</legend>
          {applicableSurfaces(tooth).map((surface) => (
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
      {!finding && (
        <>
          {condition && !!suggestions.data?.length && (
            <fieldset className="choice-group suggestions">
              <legend>Usual treatment for {conditionLabel[condition].toLowerCase()}</legend>
              {suggestions.data.map((item) => (
                <button
                  type="button"
                  key={item.catalogId}
                  className={procedure === item.catalogId ? 'suggestion selected' : 'suggestion'}
                  aria-pressed={procedure === item.catalogId}
                  onClick={() => setProcedure(procedure === item.catalogId ? '' : item.catalogId)}
                >
                  <span className="procedure-code">{item.code}</span>
                  <strong>{item.name}</strong>
                  {item.detail && <span className="muted"> · {item.detail}</span>}
                  <span> · {usd(item.fee)}</span>
                  <small className="muted">{item.reason}</small>
                </button>
              ))}
            </fieldset>
          )}
          <label className="field">
            <span>Propose treatment (optional)</span>
            <select value={procedure} onChange={(event) => setProcedure(event.target.value)}>
              <option value="">No treatment yet</option>
              {catalog.data?.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.code ? `${item.code} ` : ''}
                  {item.name} · {usd(item.fee)}
                </option>
              ))}
            </select>
          </label>
        </>
      )}
      {needsSurface && <p className="error">This treatment needs at least one surface.</p>}
      {!hasContent && <p className="muted">Write a note or flag a condition to save.</p>}
      <div className="inline-actions">
        <button
          className="primary-button"
          disabled={!canSave || save.isPending}
          aria-busy={save.isPending}
        >
          {save.isPending ? 'Saving…' : finding ? 'Save changes' : 'Save note'}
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
