import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import { listAppliances, saveAppliance, type Appliance } from '../orders/order-api';

export function ApplianceSettings() {
  const appliances = useQuery({
    queryKey: ['appliances'],
    queryFn: ({ signal }) => listAppliances(signal),
  });

  return (
    <section className="surface form-surface">
      <h2>Appliances</h2>
      <p className="muted">
        Set once per appliance. Ordering uses these to plan printing and the fitting visit
        automatically. The materials, workflow tags and durations are synthetic placeholders: verify
        each against the manufacturer&apos;s instructions for use before relying on them.
      </p>
      {appliances.isPending && <p role="status">Loading appliances…</p>}
      {appliances.isError && <p role="alert">Unable to load appliances.</p>}
      {appliances.data?.map((appliance) => (
        <ApplianceForm key={appliance.version} appliance={appliance} />
      ))}
    </section>
  );
}

const durations = [
  ['setupMinutes', 'Setup'],
  ['printMinutes', 'Print'],
  ['unloadMinutes', 'Unload'],
  ['postProcessMinutes', 'Wash and cure'],
  ['deliveryBufferMinutes', 'Buffer before fitting'],
] as const;

function ApplianceForm({ appliance }: { appliance: Appliance }) {
  const queryClient = useQueryClient();
  const [saved, setSaved] = useState(false);
  const mutation = useMutation({
    mutationFn: (data: FormData) =>
      saveAppliance(appliance.id, {
        version: appliance.version,
        material: String(data.get('material') ?? ''),
        compatibilityTag: String(data.get('tag') ?? ''),
        setupMinutes: Number(data.get('setupMinutes')),
        printMinutes: Number(data.get('printMinutes')),
        unloadMinutes: Number(data.get('unloadMinutes')),
        postProcessMinutes: Number(data.get('postProcessMinutes')),
        deliveryBufferMinutes: Number(data.get('deliveryBufferMinutes')),
      }),
    onSuccess: async () => {
      setSaved(true);
      await queryClient.invalidateQueries({ queryKey: ['appliances'] });
    },
  });

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSaved(false);
    mutation.mutate(new FormData(event.currentTarget));
  }

  return (
    <form className="appliance-form" onSubmit={submit} aria-label={appliance.name}>
      <div className="section-heading">
        <h3>{appliance.name}</h3>
        <span className="record-reference">{appliance.category}</span>
      </div>
      <div className="form-grid">
        <div className="field">
          <label htmlFor={`material-${appliance.id}`}>Material</label>
          <input
            id={`material-${appliance.id}`}
            name="material"
            required
            maxLength={120}
            defaultValue={appliance.material}
          />
        </div>
        <div className="field">
          <label htmlFor={`tag-${appliance.id}`}>Workflow tag</label>
          <input
            id={`tag-${appliance.id}`}
            name="tag"
            required
            maxLength={60}
            defaultValue={appliance.compatibilityTag}
          />
        </div>
        {durations.map(([name, label]) => (
          <div className="field" key={name}>
            <label htmlFor={`${name}-${appliance.id}`}>{label} (min)</label>
            <input
              id={`${name}-${appliance.id}`}
              name={name}
              type="number"
              min={name === 'deliveryBufferMinutes' ? 0 : 1}
              max={1440}
              required
              defaultValue={appliance[name]}
            />
          </div>
        ))}
      </div>
      <div className="form-actions">
        <button className="primary-button" disabled={mutation.isPending}>
          Save {appliance.name}
        </button>
        {saved && <span role="status">Saved.</span>}
        {mutation.isError && (
          <span className="error" role="alert">
            {mutation.error instanceof ApiError ? mutation.error.message : 'Unable to save.'}
          </span>
        )}
      </div>
    </form>
  );
}
