import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import { usd } from '../billing/ledger-api';
import { feeSchedulesKey, loadFeeSchedules } from '../practice/practice-api';
import {
  insuranceKeys,
  loadCarriers,
  loadPlans,
  saveCarrier,
  savePlan,
  type Carrier,
  type FrequencyLimit,
  type InsurancePlan,
} from './insurance-api';

/** Carriers and the plans patients enrol in. Each plan holds its coverage rules, so nobody retypes them per patient. */
export function InsuranceSettings() {
  const carriers = useQuery({
    queryKey: insuranceKeys.carriers,
    queryFn: ({ signal }) => loadCarriers(signal),
  });
  const plans = useQuery({
    queryKey: insuranceKeys.plans,
    queryFn: ({ signal }) => loadPlans(signal),
  });
  const [carrier, setCarrier] = useState<Carrier | 'new' | null>(null);
  const [plan, setPlan] = useState<InsurancePlan | 'new' | null>(null);

  if (carriers.isPending || plans.isPending)
    return <p role="status">Loading insurance settings…</p>;
  if (carriers.isError || plans.isError)
    return (
      <p role="alert" className="error">
        Unable to load insurance settings.
      </p>
    );

  return (
    <>
      <section className="surface form-surface" aria-labelledby="carriers-heading">
        <div className="section-heading">
          <h2 id="carriers-heading">Insurance carriers</h2>
          {!carrier && (
            <button className="secondary-button" onClick={() => setCarrier('new')}>
              New carrier
            </button>
          )}
        </div>
        {carrier && (
          <CarrierForm
            key={carrier === 'new' ? 'new' : carrier.version}
            existing={carrier === 'new' ? undefined : carrier}
            close={() => setCarrier(null)}
          />
        )}
        <ul className="record-list">
          {carriers.data.map((item) => (
            <li key={item.id}>
              <div className="section-heading">
                <strong>
                  {item.name}
                  {item.active ? '' : ' (inactive)'}
                </strong>
                <button className="text-button" onClick={() => setCarrier(item)}>
                  Edit
                </button>
              </div>
              <p className="record-reference">
                Payer ID {item.payerId ?? '—'}
                {item.phone ? ` · ${item.phone}` : ''}
              </p>
            </li>
          ))}
        </ul>
      </section>
      <section className="surface form-surface" aria-labelledby="plans-heading">
        <div className="section-heading">
          <h2 id="plans-heading">Insurance plans</h2>
          {!plan && !!carriers.data.length && (
            <button className="secondary-button" onClick={() => setPlan('new')}>
              New plan
            </button>
          )}
        </div>
        {plan && (
          <PlanForm
            key={plan === 'new' ? 'new' : plan.version}
            existing={plan === 'new' ? undefined : plan}
            carriers={carriers.data}
            close={() => setPlan(null)}
          />
        )}
        {!plans.data.length && (
          <p className="muted">No plans yet. Add a carrier, then its plans.</p>
        )}
        <ul className="record-list">
          {plans.data.map((item) => (
            <li key={item.id}>
              <div className="section-heading">
                <strong>
                  {item.carrierName} · {item.name}
                  {item.active ? '' : ' (inactive)'}
                </strong>
                <button className="text-button" onClick={() => setPlan(item)}>
                  Edit
                </button>
              </div>
              <p className="record-reference">
                Max {usd(item.annualMaximum.toFixed(2))} · Deductible{' '}
                {usd(item.deductible.toFixed(2))} · {item.preventivePercent}/{item.basicPercent}/
                {item.majorPercent}%
                {item.limits.length
                  ? ` · ${item.limits.map((limit) => `${limit.label} ${limit.count}/${limit.months} mo`).join(', ')}`
                  : ''}
              </p>
            </li>
          ))}
        </ul>
      </section>
    </>
  );
}

function CarrierForm({ existing, close }: { existing?: Carrier; close: () => void }) {
  const queryClient = useQueryClient();
  const [name, setName] = useState(existing?.name ?? '');
  const [payerId, setPayerId] = useState(existing?.payerId ?? '');
  const [phone, setPhone] = useState(existing?.phone ?? '');
  const [active, setActive] = useState(existing?.active ?? true);
  const save = useMutation({
    mutationFn: () =>
      saveCarrier(
        { name: name.trim(), payerId: payerId.trim() || null, phone: phone.trim() || null, active },
        existing,
      ),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: insuranceKeys.carriers }),
        queryClient.invalidateQueries({ queryKey: insuranceKeys.plans }),
      ]);
      close();
    },
  });

  function submit(event: FormEvent) {
    event.preventDefault();
    if (name.trim()) save.mutate();
  }

  return (
    <form
      className="sub-form"
      onSubmit={submit}
      aria-label={existing ? `Edit ${existing.name}` : 'New carrier'}
    >
      <div className="form-grid">
        <div className="field">
          <label htmlFor="carrier-name">Carrier name</label>
          <input
            id="carrier-name"
            required
            maxLength={100}
            value={name}
            onChange={(e) => setName(e.target.value)}
          />
        </div>
        <div className="field">
          <label htmlFor="carrier-payer">Payer ID (for electronic claims)</label>
          <input
            id="carrier-payer"
            maxLength={20}
            value={payerId}
            onChange={(e) => setPayerId(e.target.value)}
          />
        </div>
        <div className="field">
          <label htmlFor="carrier-phone">Phone</label>
          <input
            id="carrier-phone"
            maxLength={30}
            value={phone}
            onChange={(e) => setPhone(e.target.value)}
          />
        </div>
        <label className="checkbox">
          <input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />{' '}
          Active
        </label>
      </div>
      {save.isError && (
        <p className="error" role="alert">
          {save.error instanceof ApiError ? save.error.message : 'Unable to save the carrier.'}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={save.isPending || !name.trim()}>
          Save carrier
        </button>
        <button className="secondary-button" type="button" onClick={close}>
          Cancel
        </button>
      </div>
    </form>
  );
}

function PlanForm({
  existing,
  carriers,
  close,
}: {
  existing?: InsurancePlan;
  carriers: Carrier[];
  close: () => void;
}) {
  const queryClient = useQueryClient();
  const schedules = useQuery({
    queryKey: feeSchedulesKey,
    queryFn: ({ signal }) => loadFeeSchedules(signal),
  });
  const [carrierId, setCarrierId] = useState(existing?.carrierId ?? carriers[0]?.id ?? '');
  const [name, setName] = useState(existing?.name ?? '');
  const [group, setGroup] = useState(existing?.groupNumber ?? '');
  const [maximum, setMaximum] = useState(String(existing?.annualMaximum ?? 1500));
  const [deductible, setDeductible] = useState(String(existing?.deductible ?? 50));
  const [preventive, setPreventive] = useState(String(existing?.preventivePercent ?? 100));
  const [basic, setBasic] = useState(String(existing?.basicPercent ?? 80));
  const [major, setMajor] = useState(String(existing?.majorPercent ?? 50));
  const [schedule, setSchedule] = useState(existing?.feeScheduleId ?? '');
  const [active, setActive] = useState(existing?.active ?? true);
  const [limits, setLimits] = useState<FrequencyLimit[]>(
    existing?.limits ?? [{ label: 'Cleanings', codes: 'D1110,D1120', count: 2, months: 12 }],
  );
  const save = useMutation({
    mutationFn: () =>
      savePlan(
        {
          carrierId,
          name: name.trim(),
          groupNumber: group.trim() || null,
          annualMaximum: Number(maximum) || 0,
          deductible: Number(deductible) || 0,
          preventivePercent: Number(preventive) || 0,
          basicPercent: Number(basic) || 0,
          majorPercent: Number(major) || 0,
          feeScheduleId: schedule || null,
          limits: limits.filter((limit) => limit.label.trim() && limit.codes.trim()),
          active,
        },
        existing,
      ),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: insuranceKeys.plans }),
        queryClient.invalidateQueries({ queryKey: ['coverage'] }),
        queryClient.invalidateQueries({ queryKey: ['treatment-estimates'] }),
      ]);
      close();
    },
  });

  function submit(event: FormEvent) {
    event.preventDefault();
    if (name.trim() && carrierId) save.mutate();
  }

  const number = (id: string, label: string, value: string, set: (value: string) => void) => (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <input id={id} inputMode="decimal" value={value} onChange={(e) => set(e.target.value)} />
    </div>
  );
  const updateLimit = (index: number, change: Partial<FrequencyLimit>) =>
    setLimits(limits.map((limit, at) => (at === index ? { ...limit, ...change } : limit)));

  return (
    <form
      className="sub-form"
      onSubmit={submit}
      aria-label={existing ? `Edit ${existing.name}` : 'New plan'}
    >
      <div className="form-grid">
        <div className="field">
          <label htmlFor="plan-carrier">Carrier</label>
          <select
            id="plan-carrier"
            value={carrierId}
            onChange={(e) => setCarrierId(e.target.value)}
          >
            {carriers.map((item) => (
              <option key={item.id} value={item.id}>
                {item.name}
              </option>
            ))}
          </select>
        </div>
        <div className="field">
          <label htmlFor="plan-name">Plan or employer name</label>
          <input
            id="plan-name"
            required
            maxLength={100}
            value={name}
            onChange={(e) => setName(e.target.value)}
          />
        </div>
        <div className="field">
          <label htmlFor="plan-group">Group number</label>
          <input
            id="plan-group"
            maxLength={40}
            value={group}
            onChange={(e) => setGroup(e.target.value)}
          />
        </div>
        {number('plan-maximum', 'Annual maximum (USD)', maximum, setMaximum)}
        {number('plan-deductible', 'Deductible (USD)', deductible, setDeductible)}
        {number('plan-preventive', 'Preventive %', preventive, setPreventive)}
        {number('plan-basic', 'Basic %', basic, setBasic)}
        {number('plan-major', 'Major %', major, setMajor)}
        <div className="field">
          <label htmlFor="plan-schedule">Contracted fees</label>
          <select id="plan-schedule" value={schedule} onChange={(e) => setSchedule(e.target.value)}>
            <option value="">Office fees</option>
            {schedules.data?.map((item) => (
              <option key={item.id} value={item.id}>
                {item.name}
              </option>
            ))}
          </select>
        </div>
        <label className="checkbox">
          <input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />{' '}
          Active
        </label>
      </div>
      <fieldset className="limit-rows">
        <legend>Frequency limits</legend>
        {limits.map((limit, index) => (
          <div className="limit-row" key={index}>
            <input
              aria-label="Limit name"
              placeholder="Cleanings"
              value={limit.label}
              onChange={(e) => updateLimit(index, { label: e.target.value })}
            />
            <input
              aria-label="Procedure codes"
              placeholder="D1110,D1120"
              value={limit.codes}
              onChange={(e) => updateLimit(index, { codes: e.target.value })}
            />
            <input
              aria-label="How many"
              type="number"
              min={1}
              value={limit.count}
              onChange={(e) => updateLimit(index, { count: Number(e.target.value) })}
            />
            <span>per</span>
            <input
              aria-label="Months"
              type="number"
              min={1}
              value={limit.months}
              onChange={(e) => updateLimit(index, { months: Number(e.target.value) })}
            />
            <span>months</span>
            <button
              type="button"
              className="text-button danger-text"
              onClick={() => setLimits(limits.filter((_, at) => at !== index))}
            >
              Remove
            </button>
          </div>
        ))}
        <button
          type="button"
          className="text-button"
          onClick={() => setLimits([...limits, { label: '', codes: '', count: 1, months: 12 }])}
        >
          Add a limit
        </button>
      </fieldset>
      {save.isError && (
        <p className="error" role="alert">
          {save.error instanceof ApiError ? save.error.message : 'Unable to save the plan.'}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={save.isPending || !name.trim() || !carrierId}>
          Save plan
        </button>
        <button className="secondary-button" type="button" onClick={close}>
          Cancel
        </button>
      </div>
    </form>
  );
}
