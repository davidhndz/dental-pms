import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '../../lib/http';
import { productionKey, replanNow } from './production-api';

/** Runs the automatic planner once, now, and says what it changed. */
export function ReplanNow() {
  const queryClient = useQueryClient();
  const replan = useMutation({
    mutationFn: replanNow,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: productionKey }),
  });

  return (
    <>
      <button
        className="secondary-button"
        type="button"
        disabled={replan.isPending}
        onClick={() => replan.mutate()}
      >
        {replan.isPending ? 'Planning…' : 'Fill idle printers now'}
      </button>
      {replan.data && (
        <span className="muted" role="status">
          {replan.data.message}
        </span>
      )}
      {replan.error && (
        <span className="error" role="alert">
          {replan.error instanceof ApiError ? replan.error.message : 'Unable to plan right now.'}
        </span>
      )}
    </>
  );
}
