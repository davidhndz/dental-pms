import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { ApiError } from '../../lib/http';
import { WeeklyHoursFields } from './WeeklyHoursFields';
import { readPractice, savePractice, type Practice } from './practice-api';

export function PracticeSettings() {
  const [saved, setSaved] = useState(false);
  const query = useQuery({
    queryKey: ['practice-settings'],
    queryFn: ({ signal }) => readPractice(signal),
  });
  if (query.isPending) return <p role="status">Loading practice settings…</p>;
  if (query.isError)
    return (
      <div>
        <p role="alert" className="error">
          Unable to load practice settings.
        </p>
        <button className="secondary-button" onClick={() => void query.refetch()}>
          Try again
        </button>
      </div>
    );
  return (
    <>
      {saved && (
        <p className="settings-feedback" role="status">
          Practice settings saved.
        </p>
      )}
      <PracticeEditor
        practice={query.data}
        key={query.data.version}
        onSaved={() => setSaved(true)}
        onChange={() => setSaved(false)}
      />
    </>
  );
}

function PracticeEditor({
  practice,
  onSaved,
  onChange,
}: {
  practice: Practice;
  onSaved: () => void;
  onChange: () => void;
}) {
  const queryClient = useQueryClient();
  const [hours, setHours] = useState(practice.hours);
  type Values = Pick<Practice, 'name' | 'timezone' | 'phone' | 'email'> & { goal: string };
  const { register, handleSubmit } = useForm<Values>({
    defaultValues: {
      ...practice,
      phone: practice.phone ?? '',
      email: practice.email ?? '',
      goal: practice.dailyProductionGoal ? String(practice.dailyProductionGoal) : '',
    },
  });
  const mutation = useMutation({
    mutationFn: ({ goal, ...values }: Values) =>
      savePractice(
        {
          ...values,
          dailyProductionGoal: goal ? Number(goal) : null,
          hours,
        },
        practice.version,
      ),
    onSuccess: (saved) => {
      queryClient.setQueryData(['practice-settings'], saved);
      onSaved();
    },
  });

  return (
    <section className="surface form-surface">
      <h2>Practice details</h2>
      <form
        className="workspace-form"
        onChange={onChange}
        onSubmit={handleSubmit((values) => mutation.mutate(values))}
      >
        <div className="form-grid">
          <div className="field">
            <label htmlFor="practice-name">Practice name</label>
            <input id="practice-name" required maxLength={200} {...register('name')} />
          </div>
          <div className="field">
            <label htmlFor="timezone">Practice timezone</label>
            <input
              id="timezone"
              required
              maxLength={100}
              placeholder="America/Los_Angeles"
              {...register('timezone')}
            />
          </div>
          <div className="field">
            <label htmlFor="practice-phone">Phone</label>
            <input id="practice-phone" type="tel" maxLength={40} {...register('phone')} />
          </div>
          <div className="field">
            <label htmlFor="practice-email">Email</label>
            <input id="practice-email" type="email" maxLength={254} {...register('email')} />
          </div>
          <div className="field">
            <label htmlFor="practice-goal">Daily production goal ($)</label>
            <input
              id="practice-goal"
              type="number"
              min={0}
              step={100}
              placeholder="Leave blank to hide"
              {...register('goal')}
            />
          </div>
        </div>
        <WeeklyHoursFields hours={hours} update={setHours} prefix="practice-hours" />
        {mutation.isError && (
          <p className="error" role="alert">
            {mutation.error instanceof ApiError
              ? mutation.error.message
              : 'Unable to save practice settings.'}
          </p>
        )}
        <div className="inline-actions">
          <button className="primary-button" disabled={mutation.isPending}>
            {mutation.isPending ? 'Saving…' : 'Save practice settings'}
          </button>
        </div>
      </form>
    </section>
  );
}
