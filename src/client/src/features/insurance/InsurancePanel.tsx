import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import { usd } from '../billing/ledger-api';
import {
  addCoverage,
  endCoverage,
  insuranceKeys,
  loadCoverage,
  loadPlans,
  updateCoverage,
  type Coverage,
  type CoverageRank,
  type CoverageValues,
  type InsurancePlan,
  type Relationship,
} from './insurance-api';

const money = (value: number) => usd(value.toFixed(2));

/** The patient's primary and secondary insurance, with what is left this year. Front desk and admins can change it. */
export function InsurancePanel({ patientId, editable }: { patientId: string; editable: boolean }) {
  const coverage = useQuery({
    queryKey: insuranceKeys.coverage(patientId),
    queryFn: ({ signal }) => loadCoverage(patientId, signal),
  });
  const [editing, setEditing] = useState<Coverage | CoverageRank | null>(null);

  if (coverage.isPending) return <p role="status">Loading insurance…</p>;
  if (coverage.isError)
    return (
      <p className="error" role="alert">
        Unable to load insurance.
      </p>
    );

  const primary = coverage.data.find((item) => item.rank === 'Primary');
  const secondary = coverage.data.find((item) => item.rank === 'Secondary');

  return (
    <section aria-labelledby="insurance-heading" className="insurance-panel">
      <div className="section-heading">
        <h2 id="insurance-heading">Insurance</h2>
        {editable && !editing && (
          <div className="inline-actions">
            {!primary && (
              <button className="secondary-button" onClick={() => setEditing('Primary')}>
                Add insurance
              </button>
            )}
            {primary && !secondary && (
              <button className="secondary-button" onClick={() => setEditing('Secondary')}>
                Add secondary
              </button>
            )}
          </div>
        )}
      </div>
      {!coverage.data.length && !editing && (
        <p className="muted">
          No insurance on file. Estimates show the full fee as the patient's share.
        </p>
      )}
      <div className="coverage-cards">
        {coverage.data.map((item) =>
          editing === item ? null : (
            <CoverageCard
              key={item.id}
              item={item}
              patientId={patientId}
              editable={editable && !editing}
              onEdit={() => setEditing(item)}
            />
          ),
        )}
      </div>
      {editing && (
        <CoverageForm
          patientId={patientId}
          existing={typeof editing === 'string' ? undefined : editing}
          rank={typeof editing === 'string' ? editing : editing.rank}
          close={() => setEditing(null)}
        />
      )}
    </section>
  );
}

function CoverageCard({
  item,
  patientId,
  editable,
  onEdit,
}: {
  item: Coverage;
  patientId: string;
  editable: boolean;
  onEdit: () => void;
}) {
  const queryClient = useQueryClient();
  const [confirming, setConfirming] = useState(false);
  const end = useMutation({
    mutationFn: () => endCoverage(item.id),
    onSuccess: () => invalidate(queryClient, patientId),
  });
  const { plan } = item;
  return (
    <article className="coverage-card" aria-label={`${item.rank} insurance`}>
      <div className="section-heading">
        <div>
          <span className="coverage-rank">{item.rank}</span>
          <strong>{plan.carrierName}</strong>
          <p className="muted">
            {plan.name}
            {plan.groupNumber ? ` · Group ${plan.groupNumber}` : ''}
          </p>
        </div>
        {editable && (
          <div className="inline-actions">
            <button className="text-button" onClick={onEdit}>
              Edit
            </button>
            {confirming ? (
              <>
                <button
                  className="danger-button"
                  disabled={end.isPending}
                  onClick={() => end.mutate()}
                >
                  Confirm end
                </button>
                <button className="text-button" onClick={() => setConfirming(false)}>
                  Keep
                </button>
              </>
            ) : (
              <button className="text-button danger-text" onClick={() => setConfirming(true)}>
                End coverage
              </button>
            )}
          </div>
        )}
      </div>
      <dl className="detail-grid compact">
        <div>
          <dt>Member ID</dt>
          <dd>{item.memberId}</dd>
        </div>
        <div>
          <dt>Subscriber</dt>
          <dd>
            {item.subscriberName}
            {item.relationship !== 'Self' ? ` (${item.relationship.toLowerCase()})` : ' (self)'}
          </dd>
        </div>
        <div>
          <dt>Annual maximum left</dt>
          <dd>
            {money(item.maximumLeft)} of {money(plan.annualMaximum)}
          </dd>
        </div>
        <div>
          <dt>Deductible left</dt>
          <dd>
            {money(item.deductibleLeft)} of {money(plan.deductible)}
          </dd>
        </div>
        <div>
          <dt>Coverage</dt>
          <dd>
            Preventive {plan.preventivePercent}% · Basic {plan.basicPercent}% · Major{' '}
            {plan.majorPercent}%
          </dd>
        </div>
        {!!plan.limits.length && (
          <div>
            <dt>Limits</dt>
            <dd>
              {plan.limits
                .map((limit) => `${limit.label}: ${limit.count} per ${limit.months} months`)
                .join(' · ')}
            </dd>
          </div>
        )}
      </dl>
      {end.isError && (
        <p className="error" role="alert">
          {end.error instanceof ApiError ? end.error.message : 'Unable to end this coverage.'}
        </p>
      )}
    </article>
  );
}

function CoverageForm({
  patientId,
  existing,
  rank,
  close,
}: {
  patientId: string;
  existing?: Coverage;
  rank: CoverageRank;
  close: () => void;
}) {
  const queryClient = useQueryClient();
  const plans = useQuery({
    queryKey: insuranceKeys.plans,
    queryFn: ({ signal }) => loadPlans(signal),
  });
  const [planId, setPlanId] = useState(existing?.plan.id ?? '');
  const [relation, setRelation] = useState<Relationship>(existing?.relationship ?? 'Self');
  const [subscriber, setSubscriber] = useState(
    existing && existing.relationship !== 'Self' ? existing.subscriberName : '',
  );
  const [subscriberBirth, setSubscriberBirth] = useState(existing?.subscriberBirthDate ?? '');
  const [memberId, setMemberId] = useState(existing?.memberId ?? '');
  const [used, setUsed] = useState(String(existing?.usedThisYear ?? 0));
  const [met, setMet] = useState(String(existing?.deductibleMet ?? 0));
  const save = useMutation({
    mutationFn: (values: CoverageValues) =>
      existing ? updateCoverage(existing, values) : addCoverage(patientId, values),
    onSuccess: async () => {
      await invalidate(queryClient, patientId);
      close();
    },
  });
  const active = plans.data?.filter((item) => item.active || item.id === planId) ?? [];
  const byCarrier = new Map<string, InsurancePlan[]>();
  for (const item of active)
    byCarrier.set(item.carrierName, [...(byCarrier.get(item.carrierName) ?? []), item]);

  function submit(event: FormEvent) {
    event.preventDefault();
    save.mutate({
      planId,
      rank,
      relationship: relation,
      subscriberName: relation === 'Self' ? null : subscriber.trim(),
      subscriberBirthDate: relation === 'Self' ? null : subscriberBirth || null,
      memberId: memberId.trim(),
      effectiveFrom: existing?.effectiveFrom ?? null,
      usedThisYear: Number(used) || 0,
      deductibleMet: Number(met) || 0,
    });
  }

  return (
    <form className="sub-form" onSubmit={submit} aria-label={`${rank} insurance`}>
      <h3>
        {existing ? 'Edit' : 'Add'} {rank.toLowerCase()} insurance
      </h3>
      <div className="form-grid">
        <div className="field">
          <label htmlFor="coverage-plan">Plan</label>
          <select
            id="coverage-plan"
            required
            value={planId}
            onChange={(event) => setPlanId(event.target.value)}
          >
            <option value="">Select a plan</option>
            {[...byCarrier].map(([carrierName, items]) => (
              <optgroup key={carrierName} label={carrierName}>
                {items.map((item) => (
                  <option key={item.id} value={item.id}>
                    {item.name}
                    {item.groupNumber ? ` (${item.groupNumber})` : ''}
                  </option>
                ))}
              </optgroup>
            ))}
          </select>
          {plans.data && !plans.data.length && (
            <small className="muted">
              No plans yet. An administrator adds them in Settings → Insurance.
            </small>
          )}
        </div>
        <div className="field">
          <label htmlFor="coverage-member">Member ID</label>
          <input
            id="coverage-member"
            required
            maxLength={40}
            value={memberId}
            onChange={(event) => setMemberId(event.target.value)}
          />
        </div>
        <div className="field">
          <label htmlFor="coverage-relationship">Patient is the subscriber's</label>
          <select
            id="coverage-relationship"
            value={relation}
            onChange={(event) => setRelation(event.target.value as Relationship)}
          >
            <option value="Self">Self (the patient is the subscriber)</option>
            <option value="Spouse">Spouse</option>
            <option value="Child">Child</option>
            <option value="Other">Other dependant</option>
          </select>
        </div>
        {relation !== 'Self' && (
          <>
            <div className="field">
              <label htmlFor="coverage-subscriber">Subscriber name</label>
              <input
                id="coverage-subscriber"
                required
                maxLength={200}
                value={subscriber}
                onChange={(event) => setSubscriber(event.target.value)}
              />
            </div>
            <div className="field">
              <label htmlFor="coverage-subscriber-birth">Subscriber date of birth</label>
              <input
                id="coverage-subscriber-birth"
                type="date"
                value={subscriberBirth}
                onChange={(event) => setSubscriberBirth(event.target.value)}
              />
            </div>
          </>
        )}
        <div className="field">
          <label htmlFor="coverage-used">Benefits used this year (USD)</label>
          <input
            id="coverage-used"
            inputMode="decimal"
            value={used}
            onChange={(event) => setUsed(event.target.value)}
          />
        </div>
        <div className="field">
          <label htmlFor="coverage-met">Deductible met (USD)</label>
          <input
            id="coverage-met"
            inputMode="decimal"
            value={met}
            onChange={(event) => setMet(event.target.value)}
          />
        </div>
      </div>
      {save.isError && (
        <p className="error" role="alert">
          {save.error instanceof ApiError ? save.error.message : 'Unable to save the insurance.'}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={save.isPending || !planId || !memberId.trim()}>
          {save.isPending ? 'Saving…' : 'Save insurance'}
        </button>
        <button className="secondary-button" type="button" onClick={close}>
          Cancel
        </button>
      </div>
    </form>
  );
}

function invalidate(queryClient: ReturnType<typeof useQueryClient>, patientId: string) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: insuranceKeys.coverage(patientId) }),
    queryClient.invalidateQueries({ queryKey: insuranceKeys.estimates(patientId) }),
    queryClient.invalidateQueries({ queryKey: ['treatment-catalog'] }),
  ]);
}
