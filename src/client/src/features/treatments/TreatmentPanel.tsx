import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { usd } from '../billing/ledger-api';
import { insuranceKeys, loadEstimates, type TreatmentEstimates } from '../insurance/insurance-api';
import { useState, type FormEvent } from 'react';
import { Link } from 'react-router';
import { applicableSurfaces } from '../clinical/chart-api';
import type { ChartTreatment } from '../clinical/ChartWorkspace';
import { parseTooth, toothLabel } from '../imaging/teeth';
import { ApiError } from '../../lib/http';
import { listAppliances } from '../orders/order-api';
import { ApplianceOrderPanel } from '../orders/ApplianceOrderPanel';
import { ApplianceOrderStatus } from '../orders/ApplianceOrderStatus';
import {
  createPlan,
  invalidateTreatment,
  listPlans,
  proposeItem,
  recordDecision,
  treatmentBookingLink,
  treatmentCatalog,
  treatmentKeys,
  type TreatmentDecision,
  type TreatmentItem,
  type TreatmentPlan,
  catalogKey,
} from './treatment-api';

export function TreatmentPanel({
  patientId,
  active,
  clinical,
  source,
}: {
  patientId: string;
  active: boolean;
  clinical: boolean;
  source?: ChartTreatment;
}) {
  const [adding, setAdding] = useState(!!source);
  const [creatingPlan, setCreatingPlan] = useState(false);
  const [planId, setPlanId] = useState('');
  const queryClient = useQueryClient();
  const plans = useQuery({
    queryKey: treatmentKeys.plans(patientId),
    queryFn: ({ signal }) => listPlans(patientId, signal),
  });
  const estimates = useQuery({
    queryKey: insuranceKeys.estimates(patientId),
    queryFn: ({ signal }) => loadEstimates(patientId, signal),
  });
  const estimateFor = new Map(estimates.data?.items.map((row) => [row.treatmentItemId, row]));
  const create = useMutation({
    mutationFn: (name: string) => createPlan(patientId, name),
    onSuccess: async (plan) => {
      await invalidateTreatment(queryClient, patientId);
      setPlanId(plan.id);
      setCreatingPlan(false);
      setAdding(true);
    },
  });

  function addPlan(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const fields = new FormData(event.currentTarget);
    create.mutate(String(fields.get('name') ?? ''));
  }

  if (plans.isPending) return <p role="status">Loading treatment plans…</p>;
  if (plans.isError)
    return (
      <div>
        <p className="error" role="alert">
          Unable to load treatment plans.
        </p>
        <button className="secondary-button" onClick={() => void plans.refetch()}>
          Try again
        </button>
      </div>
    );

  const records = plans.data;
  return (
    <>
      <ApplianceOrderStatus patientId={patientId} />
      <section className="surface form-surface">
        <div className="section-heading">
          <h2>Treatment plans</h2>
          {clinical && active && (
            <div className="inline-actions">
              {!creatingPlan && (
                <button className="secondary-button" onClick={() => setCreatingPlan(true)}>
                  New plan
                </button>
              )}
              {!!records.length && !adding && (
                <button className="primary-button" onClick={() => setAdding(true)}>
                  Propose treatment
                </button>
              )}
            </div>
          )}
        </div>
        {active && clinical && (creatingPlan || (adding && !records.length)) && (
          <form className="sub-form" onSubmit={addPlan}>
            <div className="field">
              <label htmlFor="treatment-plan-name">Plan name</label>
              <input id="treatment-plan-name" name="name" required maxLength={100} />
            </div>
            {create.isError && (
              <p className="error" role="alert">
                {message(create.error, 'Unable to create the plan.')}
              </p>
            )}
            <div className="inline-actions">
              <button className="primary-button" disabled={create.isPending}>
                Save plan
              </button>
              <button
                className="secondary-button"
                type="button"
                onClick={() => {
                  setCreatingPlan(false);
                  setAdding(false);
                }}
              >
                Cancel
              </button>
            </div>
          </form>
        )}
        {active && clinical && adding && !!records.length && !creatingPlan && (
          <ProposalForm
            patientId={patientId}
            plans={records}
            defaultPlan={planId || records[0].id}
            source={source}
            close={() => setAdding(false)}
          />
        )}
        {!records.length && <p className="muted">No treatment plans recorded.</p>}
        {estimates.data && estimates.data.items.length > 0 && (
          <aside className="estimate-summary" aria-label="Open treatment estimate">
            <div>
              <span className="muted">Open treatment</span>
              <strong>{usd(estimates.data.totalFee)}</strong>
            </div>
            <div>
              <span className="muted">Insurance (estimate)</span>
              <strong>{usd(estimates.data.totalInsurance)}</strong>
            </div>
            <div>
              <span className="muted">Patient (estimate)</span>
              <strong>{usd(estimates.data.totalPatient)}</strong>
            </div>
            <p className="muted">
              {estimates.data.hasCoverage
                ? `From ${estimates.data.planLabel ?? 'the plan on file'}. Estimates, not a guarantee of benefits.`
                : 'No insurance on file, so the patient pays the full fee.'}
            </p>
          </aside>
        )}
        {records.map((plan) => (
          <section className="treatment-plan" key={plan.id}>
            <h3>{plan.name}</h3>
            {!plan.items.length ? (
              <p className="muted">No procedures proposed in this plan.</p>
            ) : (
              <ul className="record-list">
                {plan.items.map((item) => (
                  <TreatmentRow
                    key={item.id}
                    item={item}
                    patientId={patientId}
                    active={active}
                    estimate={estimateFor.get(item.id)}
                  />
                ))}
              </ul>
            )}
          </section>
        ))}
      </section>
    </>
  );
}

function ProposalForm({
  patientId,
  plans,
  defaultPlan,
  source,
  close,
}: {
  patientId: string;
  plans: TreatmentPlan[];
  defaultPlan: string;
  source?: ChartTreatment;
  close: () => void;
}) {
  const [catalogId, setCatalog] = useState('');
  const [tooth, setTooth] = useState(source ? toothLabel(source.tooth) : '');
  const queryClient = useQueryClient();
  const catalog = useQuery({
    queryKey: catalogKey(patientId),
    queryFn: ({ signal }) => treatmentCatalog(signal, patientId),
  });
  const selected = catalog.data?.find((item) => item.id === catalogId);
  const mutation = useMutation({
    mutationFn: ({ id, values }: { id: string; values: Parameters<typeof proposeItem>[1] }) =>
      proposeItem(id, values),
    onSuccess: async () => {
      await invalidateTreatment(queryClient, patientId);
      close();
    },
  });
  const number = parseTooth(tooth);
  const surfaces = number ? applicableSurfaces(number) : [];
  const fromFinding = source?.tooth === number ? source : undefined;

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    mutation.mutate({
      id: String(data.get('plan')),
      values: {
        catalogId,
        toothNumber: number ?? null,
        surfaces: surfaces.filter((surface) => data.getAll('surface').includes(surface)),
        findingId: fromFinding?.findingId,
      },
    });
  }

  return (
    <form className="sub-form" onSubmit={submit}>
      <h3>Propose treatment</h3>
      {source?.findingId && (
        <p className="muted">From the selected finding on tooth {toothLabel(source.tooth)}.</p>
      )}
      <div className="form-grid">
        <div className="field">
          <label htmlFor="proposal-plan">Plan</label>
          <select id="proposal-plan" name="plan" defaultValue={defaultPlan}>
            {plans.map((plan) => (
              <option key={plan.id} value={plan.id}>
                {plan.name}
              </option>
            ))}
          </select>
        </div>
        <div className="field">
          <label htmlFor="proposal-procedure">Procedure</label>
          <select
            id="proposal-procedure"
            value={catalogId}
            onChange={(event) => setCatalog(event.target.value)}
            required
          >
            <option value="">Select procedure</option>
            {catalog.data?.map((item) => (
              <option key={item.id} value={item.id}>
                {item.code} {item.name} · {usd(item.fee)}
                {item.fee !== item.officeFee ? ' (fee schedule)' : ''}
              </option>
            ))}
          </select>
        </div>
        <div className="field">
          <label htmlFor="proposal-tooth">Tooth (1–32 or A–T)</label>
          <input
            id="proposal-tooth"
            type="text"
            inputMode="text"
            maxLength={2}
            pattern="([1-9]|[12][0-9]|3[0-2]|[A-Ta-t])"
            required={!!selected?.requiresTooth}
            value={tooth}
            onChange={(event) => setTooth(event.target.value)}
          />
        </div>
      </div>
      {surfaces.length > 0 && (
        <fieldset key={tooth}>
          <legend>Surfaces{selected?.requiresSurface ? ' (required)' : ''}</legend>
          <div className="inline-actions">
            {surfaces.map((surface) => (
              <label className="checkbox" key={surface}>
                <input
                  type="checkbox"
                  name="surface"
                  value={surface}
                  defaultChecked={fromFinding?.surfaces?.includes(surface)}
                />
                {surface}
              </label>
            ))}
          </div>
        </fieldset>
      )}
      {catalog.isPending && <p role="status">Loading procedure catalog…</p>}
      {catalog.isError && (
        <p className="error" role="alert">
          Unable to load the procedure catalog.
        </p>
      )}
      {catalog.data?.length === 0 && <p className="muted">No active procedures in the catalog.</p>}
      {mutation.isError && (
        <p className="error" role="alert">
          {message(mutation.error, 'Unable to propose treatment.')}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={mutation.isPending || !selected}>
          Save proposal
        </button>
        <button className="secondary-button" type="button" onClick={close}>
          Cancel
        </button>
      </div>
    </form>
  );
}

function TreatmentRow({
  item,
  patientId,
  active,
  estimate,
}: {
  item: TreatmentItem;
  estimate?: TreatmentEstimates['items'][number];
  patientId: string;
  active: boolean;
}) {
  const queryClient = useQueryClient();
  const mutation = useMutation({
    mutationFn: (decision: TreatmentDecision) => recordDecision(item, decision),
    onSuccess: () => invalidateTreatment(queryClient, patientId),
  });
  const allowed = active && ['Proposed', 'Accepted', 'Scheduled'].includes(item.status);
  const [ordering, setOrdering] = useState(false);
  const appliances = useQuery({
    queryKey: ['appliances'],
    queryFn: ({ signal }) => listAppliances(signal),
    staleTime: 5 * 60_000,
  });
  const canOrder =
    active &&
    ['Proposed', 'Accepted'].includes(item.status) &&
    !!appliances.data?.some((appliance) => appliance.id === item.catalogId);

  return (
    <li>
      <div className="section-heading">
        <strong>
          {item.procedureCode && <span className="procedure-code">{item.procedureCode}</span>}
          {item.procedureName}
        </strong>
        <span className="status-active">{item.status}</span>
      </div>
      <p className="record-reference">
        {item.durationMinutes} min{item.quotedFee ? ` · Quoted ${usd(item.quotedFee)}` : ''}
        {item.toothNumber ? ` · Tooth ${toothLabel(item.toothNumber)}` : ''}
        {item.surfaces.length ? ` · ${item.surfaces.join(', ')}` : ''}
      </p>
      {estimate && (
        <p
          className="record-reference estimate-line"
          title={estimate.lines
            .map((line) => `${line.label}: ${usd(line.amount.toFixed(2))}`)
            .join('\n')}
        >
          Insurance {usd(estimate.insurancePays)}
          {estimate.secondaryPays !== '0.00' ? ` (secondary ${usd(estimate.secondaryPays)})` : ''} ·
          Patient {usd(estimate.patientPays)}
          {estimate.lines.some((line) => line.label.includes('limit reached')) && (
            <span className="status-warning"> · Frequency limit reached</span>
          )}
        </p>
      )}
      {canOrder && !ordering && (
        <button className="primary-button" type="button" onClick={() => setOrdering(true)}>
          Order appliance
        </button>
      )}
      {ordering && (
        <ApplianceOrderPanel patientId={patientId} item={item} close={() => setOrdering(false)} />
      )}
      {item.status === 'Accepted' && active && !canOrder && (
        <Link className="text-button" to={treatmentBookingLink(patientId, item)}>
          Schedule treatment
        </Link>
      )}
      {item.appointmentId && <span className="record-reference">Linked to an appointment</span>}
      {allowed && (
        <div className="inline-actions">
          {item.status === 'Proposed' && (
            <>
              <button
                className="secondary-button"
                disabled={mutation.isPending}
                onClick={() => mutation.mutate('accept')}
              >
                Record acceptance
              </button>
              <button
                className="secondary-button"
                disabled={mutation.isPending}
                onClick={() => mutation.mutate('decline')}
              >
                Record decline
              </button>
            </>
          )}
          <button
            className="text-button danger-text"
            disabled={mutation.isPending}
            onClick={() => mutation.mutate('cancel')}
          >
            Cancel treatment
          </button>
        </div>
      )}
      {mutation.isError && (
        <p className="error" role="alert">
          {message(mutation.error, 'Unable to record that decision.')}
        </p>
      )}
    </li>
  );
}

function message(error: unknown, fallback: string) {
  return error instanceof ApiError ? error.message : fallback;
}
