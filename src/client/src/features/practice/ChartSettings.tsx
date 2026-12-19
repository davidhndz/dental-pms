import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp } from 'lucide-react';
import { useState } from 'react';
import { ApiError } from '../../lib/http';
import {
  chartFlagsKey,
  conditionLabel,
  loadChartFlags,
  saveChartFlags,
  type ChartFlags,
  type ToothCondition,
} from '../clinical/chart-api';

/** Which conditions show as one-tap flags on a tooth note, and in what order. */
export function ChartSettings() {
  const query = useQuery({
    queryKey: chartFlagsKey,
    queryFn: ({ signal }) => loadChartFlags(signal),
  });
  if (query.isPending) return <p role="status">Loading chart settings…</p>;
  if (query.isError)
    return (
      <p role="alert" className="error">
        Unable to load chart settings.
      </p>
    );
  return <ChartFlagEditor key={query.data.version} settings={query.data} />;
}

function ChartFlagEditor({ settings }: { settings: ChartFlags }) {
  const queryClient = useQueryClient();
  const [shown, setShown] = useState<ToothCondition[]>(settings.flags);
  const hidden = settings.all.filter((item) => !shown.includes(item));
  const save = useMutation({
    mutationFn: () => saveChartFlags(shown, settings.version),
    onSuccess: async (saved) => {
      queryClient.setQueryData(chartFlagsKey, saved);
      // Saving changes the practice record's version, which the practice form also checks.
      await queryClient.invalidateQueries({ queryKey: ['practice-settings'] });
    },
  });
  const changed = shown.join() !== settings.flags.join();

  function move(index: number, by: number) {
    setShown((current) => {
      const next = [...current];
      const [item] = next.splice(index, 1);
      next.splice(index + by, 0, item as ToothCondition);
      return next;
    });
    save.reset();
  }

  return (
    <section className="surface form-surface">
      <h2>Chart quick flags</h2>
      <p className="muted">
        These conditions show as one-tap flags when someone writes a note on a tooth. A note never
        needs a flag, and any flag already recorded stays on the chart.
      </p>
      <ol className="flag-order" aria-label="Quick flags shown">
        {shown.map((item, index) => (
          <li key={item}>
            <span>{conditionLabel[item]}</span>
            <span className="inline-actions">
              <button
                type="button"
                className="icon-text-button"
                aria-label={`Move ${conditionLabel[item]} up`}
                disabled={index === 0}
                onClick={() => move(index, -1)}
              >
                <ArrowUp size={16} aria-hidden="true" />
              </button>
              <button
                type="button"
                className="icon-text-button"
                aria-label={`Move ${conditionLabel[item]} down`}
                disabled={index === shown.length - 1}
                onClick={() => move(index, 1)}
              >
                <ArrowDown size={16} aria-hidden="true" />
              </button>
              <button
                type="button"
                className="text-button"
                disabled={shown.length === 1}
                onClick={() => {
                  setShown((current) => current.filter((value) => value !== item));
                  save.reset();
                }}
              >
                Hide
              </button>
            </span>
          </li>
        ))}
      </ol>
      {hidden.length > 0 && (
        <>
          <h3>Hidden</h3>
          <ul className="flag-order">
            {hidden.map((item) => (
              <li key={item}>
                <span>{conditionLabel[item]}</span>
                <button
                  type="button"
                  className="text-button"
                  onClick={() => {
                    setShown((current) => [...current, item]);
                    save.reset();
                  }}
                >
                  Show
                </button>
              </li>
            ))}
          </ul>
        </>
      )}
      {save.isSuccess && !changed && (
        <p className="settings-feedback" role="status">
          Chart quick flags saved.
        </p>
      )}
      {save.isError && (
        <p className="error" role="alert">
          {save.error instanceof ApiError ? save.error.message : 'Unable to save the quick flags.'}
        </p>
      )}
      <div className="inline-actions">
        <button
          className="primary-button"
          disabled={!changed || save.isPending}
          onClick={() => save.mutate()}
        >
          {save.isPending ? 'Saving…' : 'Save quick flags'}
        </button>
      </div>
    </section>
  );
}
