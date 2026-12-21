import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Cpu } from 'lucide-react';
import {
  getSegmentation,
  getSegmentationStatus,
  imagingKeys,
  runSegmentation,
  type ScanSummary,
  type Segmentation,
} from './imaging-api';
import { toothLabel } from './teeth';
import { ApiError } from '../../lib/http';

export type LabelView = 'expert' | 'ai' | null;

const percent = (value: number) => `${Math.round(value * 100)}%`;

/**
 * Demo branch: runs the iMeshSegNet model on the scan and compares its tooth labels with the expert's.
 * Hidden unless the server has the segmentation service.
 */
export default function SegmentationPanel({
  scan,
  view,
  onView,
}: {
  scan: ScanSummary;
  view: LabelView;
  onView: (view: LabelView) => void;
}) {
  const queryClient = useQueryClient();
  const status = useQuery({
    queryKey: imagingKeys.segmentationStatus,
    queryFn: ({ signal }) => getSegmentationStatus(signal),
    staleTime: Infinity,
  });
  const enabled = status.data?.enabled ?? false;
  const saved = useQuery({
    queryKey: imagingKeys.segmentation(scan.id),
    queryFn: ({ signal }) => getSegmentation(scan.id, signal),
    enabled,
  });
  const run = useMutation({
    mutationFn: () => runSegmentation(scan.id),
    onSuccess: (result) => {
      queryClient.setQueryData(imagingKeys.segmentation(scan.id), result);
      // A scan without labels now picks teeth by the model's.
      void queryClient.invalidateQueries({ queryKey: imagingKeys.scans(scan.id) });
      void queryClient.invalidateQueries({ queryKey: ['scans'] });
      void queryClient.invalidateQueries({ queryKey: imagingKeys.teeth(scan.id) });
      onView('ai');
    },
  });

  if (!enabled) return null;
  const result = saved.data ?? run.data ?? null;

  return (
    <section className="segmentation" aria-label="AI tooth segmentation">
      <header>
        <h3>
          <Cpu size={16} aria-hidden="true" /> AI tooth segmentation
        </h3>
        {!result && (
          <button
            type="button"
            className="primary-button"
            onClick={() => run.mutate()}
            disabled={run.isPending || !scan.arch}
          >
            {run.isPending ? 'Segmenting…' : 'Segment with AI'}
          </button>
        )}
      </header>
      {!result && !run.isPending && (
        <p className="muted">
          {scan.arch
            ? 'Runs iMeshSegNet, a model trained on 1,200 labelled scans, on this scan on the server CPU.'
            : 'The scan needs its jaw (upper or lower) recorded first.'}
        </p>
      )}
      {run.isPending && (
        <p className="muted" role="status">
          Simplifying the scan to 10,000 triangles and running the model. Usually 3–8 seconds.
        </p>
      )}
      {run.isError && (
        <p className="error" role="alert">
          {run.error instanceof ApiError ? run.error.message : 'Segmentation failed.'}
        </p>
      )}
      {result && <Result result={result} view={view} onView={onView} />}
    </section>
  );
}

export function Result({
  result,
  view,
  onView,
  inbox = false,
}: {
  result: Segmentation;
  view: LabelView;
  inbox?: boolean;
  onView: (view: LabelView) => void;
}) {
  const score = result.score;
  const misnumbered = score?.teeth.filter(
    (item) =>
      item.dice < 0.5 &&
      item.modelCalledIt != null &&
      item.modelCalledIt !== 0 &&
      item.modelCalledIt !== item.tooth,
  );
  return (
    <>
      {result.labelsOnRecord && !inbox && (
        <p className="muted">
          The teeth on this scan were labelled by the AI model
          {result.hasReference ? '' : ' (no expert labels to compare with)'}. Clicking a tooth, the
          chart and notes use these labels.
        </p>
      )}
      <div className="segmented-control" role="group" aria-label="Tooth labels shown">
        {result.hasReference && (
          <button type="button" aria-pressed={view === 'expert'} onClick={() => onView('expert')}>
            Expert labels
          </button>
        )}
        <button type="button" aria-pressed={view === 'ai'} onClick={() => onView('ai')}>
          AI labels
        </button>
        {!inbox && (
          <button type="button" aria-pressed={view === null} onClick={() => onView(null)}>
            Chart colours
          </button>
        )}
      </div>
      <dl className="segmentation-stats">
        <div>
          <dt>Time</dt>
          <dd>
            {result.seconds.toFixed(1)} s{' '}
            <span className="muted">({result.inferenceSeconds.toFixed(1)} s in the network)</span>
          </dd>
        </div>
        {score && (
          <>
            <div>
              <dt>Tooth outlines (Dice, teeth vs gum)</dt>
              <dd>{percent(score.teethVsGumDice)}</dd>
            </div>
            <div>
              <dt>Tooth numbers (mean Dice per tooth)</dt>
              <dd>{percent(score.meanToothDice)}</dd>
            </div>
            <div>
              <dt>Triangles labelled the same as the expert</dt>
              <dd>{percent(score.trianglesCorrect)}</dd>
            </div>
          </>
        )}
      </dl>
      {misnumbered && misnumbered.length > 0 && (
        <p className="muted">
          Found but numbered differently:{' '}
          {misnumbered
            .map((item) => `${toothLabel(item.tooth)} → ${toothLabel(item.modelCalledIt!)}`)
            .join(', ')}
          .
        </p>
      )}
      {!score && !result.labelsOnRecord && (
        <p className="muted">No expert labels on this scan to compare with.</p>
      )}
      <p className="segmentation-note muted">
        {result.heldOut === true
          ? 'This scan is in Teeth3DS’s test set: the model never saw it in training.'
          : result.heldOut === false
            ? 'This scan was part of the model’s training data, so the score is optimistic. The authors report Dice 0.914 on 600 held-out test scans.'
            : 'Not a Teeth3DS scan. The authors report Dice 0.914 on 600 held-out test scans.'}{' '}
        Model: iMeshSegNet, Teeth3DS checkpoint (MIT). For demonstration, not clinical use.
      </p>
    </>
  );
}
