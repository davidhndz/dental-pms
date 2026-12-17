import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import { WeeklyHoursFields } from './WeeklyHoursFields';
import {
  readAvailability,
  saveAvailability,
  type Availability,
  type DirectoryEntry,
  type UnavailablePeriod,
} from './practice-api';

export function AvailabilityEditor({
  provider,
  close,
}: {
  provider: DirectoryEntry;
  close: () => void;
}) {
  const query = useQuery({
    queryKey: ['provider-availability', provider.resourceId],
    queryFn: ({ signal }) => readAvailability(provider.resourceId ?? '', signal),
    enabled: !!provider.resourceId,
  });

  if (query.isPending) return <p role="status">Loading provider availability…</p>;
  if (query.isError)
    return (
      <div>
        <p className="error" role="alert">
          Unable to load provider availability.
        </p>
        <button className="secondary-button" onClick={() => void query.refetch()}>
          Try again
        </button>
        <button className="secondary-button" onClick={close}>
          Cancel
        </button>
      </div>
    );

  return <AvailabilityForm initial={query.data} provider={provider} close={close} />;
}

function AvailabilityForm({
  initial,
  provider,
  close,
}: {
  initial: Availability;
  provider: DirectoryEntry;
  close: () => void;
}) {
  const [hours, setHours] = useState(initial.hours);
  const [exceptions, setExceptions] = useState(initial.exceptions);
  const queryClient = useQueryClient();
  const mutation = useMutation({
    mutationFn: () =>
      saveAvailability(provider.resourceId ?? '', {
        version: initial.version,
        hours,
        exceptions,
      }),
    onSuccess: async (saved) => {
      queryClient.setQueryData(['provider-availability', provider.resourceId], saved);
      await queryClient.invalidateQueries({ queryKey: ['settings-directory', 'providers'] });
      close();
    },
  });

  function editException(index: number, patch: Partial<UnavailablePeriod>) {
    setExceptions(
      exceptions.map((item, current) => (index === current ? { ...item, ...patch } : item)),
    );
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    mutation.mutate();
  }

  return (
    <section className="surface form-surface">
      <h2>{provider.displayName} availability</h2>
      <form className="workspace-form" onSubmit={submit}>
        <WeeklyHoursFields hours={hours} update={setHours} prefix="provider-hours" />
        <fieldset className="schedule-fields">
          <legend>Unavailable periods</legend>
          {exceptions.length > 0 && (
            <p className="muted">Enter a date and time with its UTC offset.</p>
          )}
          {exceptions.map((period, index) => (
            <div className="exception-row" key={index}>
              <div className="field">
                <label htmlFor={`exception-start-${index}`}>Start</label>
                <input
                  id={`exception-start-${index}`}
                  required
                  placeholder="2026-12-21T09:00:00-08:00"
                  value={period.startAt}
                  onChange={(event) => editException(index, { startAt: event.target.value })}
                />
              </div>
              <div className="field">
                <label htmlFor={`exception-end-${index}`}>End</label>
                <input
                  id={`exception-end-${index}`}
                  required
                  placeholder="2026-12-21T12:00:00-08:00"
                  value={period.endAt}
                  onChange={(event) => editException(index, { endAt: event.target.value })}
                />
              </div>
              <div className="field">
                <label htmlFor={`exception-reason-${index}`}>Reason</label>
                <input
                  id={`exception-reason-${index}`}
                  required
                  maxLength={200}
                  value={period.reason}
                  onChange={(event) => editException(index, { reason: event.target.value })}
                />
              </div>
              <button
                className="secondary-button"
                type="button"
                onClick={() => setExceptions(exceptions.filter((_, i) => i !== index))}
              >
                Remove
              </button>
            </div>
          ))}
          <button
            className="secondary-button"
            type="button"
            onClick={() => setExceptions([...exceptions, { startAt: '', endAt: '', reason: '' }])}
          >
            Add unavailable period
          </button>
        </fieldset>
        {mutation.isError && (
          <p className="error" role="alert">
            {mutation.error instanceof ApiError
              ? mutation.error.message
              : 'Unable to save availability.'}
          </p>
        )}
        <div className="inline-actions">
          <button className="primary-button" disabled={mutation.isPending}>
            {mutation.isPending ? 'Saving…' : 'Save availability'}
          </button>
          <button className="secondary-button" type="button" onClick={close}>
            Cancel
          </button>
        </div>
      </form>
    </section>
  );
}
