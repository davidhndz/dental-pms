import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { injectEvent, loadSimulator, productionKey, setSimulator } from './production-api';

/** Demo-only: how fast the simulated printers run, and buttons that make things happen on them. */
export function DemoControls() {
  const queryClient = useQueryClient();
  const simulator = useQuery({
    queryKey: ['demo', 'simulator'],
    queryFn: ({ signal }) => loadSimulator(signal),
    retry: false,
    staleTime: 30_000,
  });
  const change = useMutation({
    mutationFn: (body: { speed?: number; paused?: boolean }) => setSimulator(body),
    onSuccess: (state) => queryClient.setQueryData(['demo', 'simulator'], state),
  });
  const inject = useMutation({
    mutationFn: (kind: string) => injectEvent(kind),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: productionKey }),
  });
  const state = simulator.data;
  if (!state?.enabled) return null;

  return (
    <section className="demo-controls" aria-label="Demo printer simulator">
      <span className="demo-tag">Demo</span>
      <strong>Simulated printers</strong>
      <label className="demo-speed">
        Speed
        <select
          value={state.speed}
          onChange={(event) => change.mutate({ speed: Number(event.target.value) })}
        >
          {[1, 10, 60, 300].map((speed) => (
            <option key={speed} value={speed}>
              {speed}x
            </option>
          ))}
        </select>
      </label>
      <button
        className="secondary-button"
        type="button"
        onClick={() => change.mutate({ paused: !state.paused })}
      >
        {state.paused ? 'Resume' : 'Pause'}
      </button>
      <span className="demo-divider" aria-hidden="true" />
      <span className="muted">Trigger</span>
      <button
        className="secondary-button"
        type="button"
        onClick={() => inject.mutate('finish-print')}
      >
        Finish a print
      </button>
      <button className="secondary-button" type="button" onClick={() => inject.mutate('low-resin')}>
        Low resin
      </button>
      <button
        className="secondary-button"
        type="button"
        onClick={() => inject.mutate('design-ready')}
      >
        Design ready
      </button>
      <button
        className="secondary-button"
        type="button"
        onClick={() => inject.mutate('fail-print')}
      >
        Fail a print
      </button>
      {inject.isError && (
        <span className="error" role="alert">
          {inject.error.message}
        </span>
      )}
    </section>
  );
}
