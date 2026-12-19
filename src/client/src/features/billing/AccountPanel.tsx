import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { Link } from 'react-router';
import { ApiError } from '../../lib/http';
import { searchPatients } from '../patients/patient-api';
import {
  accountKeys,
  cancelPaymentPlan,
  createPaymentPlan,
  loadFamily,
  setGuarantor,
  type PaymentPlan,
} from './account-api';
import { usd, type Account } from './ledger-api';

/**
 * The family account above the ledger: who pays, what insurance and the patient each still owe, how old it is, and
 * the payment plans with their installments.
 */
export function AccountPanel({ patientId, active }: { patientId: string; active: boolean }) {
  const family = useQuery({
    queryKey: accountKeys.family(patientId),
    queryFn: ({ signal }) => loadFamily(patientId, signal),
  });
  const [linking, setLinking] = useState(false);
  const [planning, setPlanning] = useState(false);

  if (family.isPending) return <p role="status">Loading the account…</p>;
  if (family.isError)
    return (
      <p className="error" role="alert">
        Unable to load the account.
      </p>
    );

  const data = family.data;
  const self = data.members.find((member) => member.id === patientId);
  const isGuarantor = data.guarantorId === patientId;
  const openPlans = data.plans.filter((plan) => !plan.cancelled);

  return (
    <section className="surface form-surface account-panel" aria-labelledby="account-heading">
      <div className="section-heading">
        <h2 id="account-heading">
          {data.members.length > 1 ? `${data.guarantorName} family account` : 'Account'}
        </h2>
        <Link className="secondary-button" to={`/patients/${patientId}/statement`}>
          Print statement
        </Link>
      </div>
      <AccountSummary account={data.account} />

      <h3>Family</h3>
      <ul className="family-list">
        {data.members.map((member) => (
          <li key={member.id}>
            <span>
              {member.id === patientId ? (
                <strong>{member.name}</strong>
              ) : (
                <Link to={`/patients/${member.id}?tab=billing`}>{member.name}</Link>
              )}
              {member.guarantor && <span className="coverage-rank">Guarantor</span>}
            </span>
            <span className="muted">Owes {usd(member.account.patientPortion)}</span>
          </li>
        ))}
      </ul>
      {active && !linking && (
        <div className="inline-actions">
          {!isGuarantor && self && (
            <GuarantorButton
              patientId={patientId}
              label="Pays for their own account"
              guarantorId={null}
            />
          )}
          {data.members.length === 1 && (
            <button className="text-button" onClick={() => setLinking(true)}>
              Add to a family (choose who pays)
            </button>
          )}
        </div>
      )}
      {linking && <GuarantorPicker patientId={patientId} close={() => setLinking(false)} />}

      <div className="section-heading">
        <h3>Payment plans</h3>
        {active && !planning && (
          <button className="text-button" onClick={() => setPlanning(true)}>
            New payment plan
          </button>
        )}
      </div>
      {planning && (
        <PlanForm
          patientId={patientId}
          suggested={data.account.patientPortion}
          close={() => setPlanning(false)}
        />
      )}
      {!openPlans.length && !planning && <p className="muted">No payment plans.</p>}
      {openPlans.map((plan) => (
        <PlanCard
          key={plan.id}
          plan={plan}
          patientId={patientId}
          showPatient={data.members.length > 1}
        />
      ))}
    </section>
  );
}

export function AccountSummary({ account }: { account: Account }) {
  const buckets: [string, string][] = [
    ['0–30 days', account.current],
    ['31–60', account.days31To60],
    ['61–90', account.days61To90],
    ['Over 90', account.over90],
  ];
  return (
    <>
      <div className="estimate-summary">
        <div>
          <span className="muted">Balance</span>
          <strong>{usd(account.balance)}</strong>
        </div>
        <div>
          <span className="muted">Insurance expected</span>
          <strong>{usd(account.insurancePending)}</strong>
        </div>
        <div>
          <span className="muted">Patient owes</span>
          <strong>{usd(account.patientPortion)}</strong>
        </div>
      </div>
      <dl className="aging-row" aria-label="Patient balance by age">
        {buckets.map(([label, value]) => (
          <div key={label} className={label === 'Over 90' && value !== '0.00' ? 'late' : ''}>
            <dt>{label}</dt>
            <dd>{usd(value)}</dd>
          </div>
        ))}
      </dl>
    </>
  );
}

function PlanCard({
  plan,
  patientId,
  showPatient,
}: {
  plan: PaymentPlan;
  patientId: string;
  showPatient: boolean;
}) {
  const queryClient = useQueryClient();
  const [confirming, setConfirming] = useState(false);
  const cancel = useMutation({
    mutationFn: () => cancelPaymentPlan(plan.id),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['family'] }),
  });
  const next = plan.installments.find((item) => item.status !== 'Paid');
  return (
    <article className="coverage-card plan-card">
      <div className="section-heading">
        <div>
          <strong>{plan.description}</strong>
          <p className="muted">
            {showPatient ? `${plan.patientName} · ` : ''}
            {usd(plan.paid)} of {usd(plan.total)} paid
            {next ? ` · next ${usd(next.amount)} due ${next.due}` : ' · paid in full'}
          </p>
        </div>
        {plan.patientId === patientId &&
          (confirming ? (
            <div className="inline-actions">
              <button
                className="danger-button"
                disabled={cancel.isPending}
                onClick={() => cancel.mutate()}
              >
                Confirm cancel
              </button>
              <button className="text-button" onClick={() => setConfirming(false)}>
                Keep
              </button>
            </div>
          ) : (
            <button className="text-button danger-text" onClick={() => setConfirming(true)}>
              Cancel plan
            </button>
          ))}
      </div>
      <ol className="installments">
        {plan.installments.map((item) => (
          <li
            key={item.number}
            className={`installment ${item.status.toLowerCase().replace(' ', '-')}`}
          >
            <span>{item.due}</span>
            <span>{usd(item.amount)}</span>
            <span>{item.status}</span>
          </li>
        ))}
      </ol>
    </article>
  );
}

function PlanForm({
  patientId,
  suggested,
  close,
}: {
  patientId: string;
  suggested: string;
  close: () => void;
}) {
  const queryClient = useQueryClient();
  const [amount, setAmount] = useState(Number(suggested) > 0 ? suggested : '');
  const [months, setMonths] = useState(6);
  const [description, setDescription] = useState('Balance');
  const save = useMutation({
    mutationFn: () =>
      createPaymentPlan(patientId, {
        amount: Number(amount).toFixed(2),
        months,
        firstDue: null,
        description,
      }),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['family'] });
      close();
    },
  });
  const monthly = Number(amount) > 0 ? Math.floor((Number(amount) / months) * 100) / 100 : 0;

  function submit(event: FormEvent) {
    event.preventDefault();
    save.mutate();
  }

  return (
    <form className="sub-form" onSubmit={submit} aria-label="New payment plan">
      <div className="form-grid">
        <div className="field">
          <label htmlFor="plan-amount">Amount (USD)</label>
          <input
            id="plan-amount"
            inputMode="decimal"
            required
            value={amount}
            onChange={(event) => setAmount(event.target.value)}
          />
        </div>
        <div className="field">
          <label htmlFor="plan-months">Months</label>
          <select
            id="plan-months"
            value={months}
            onChange={(event) => setMonths(Number(event.target.value))}
          >
            {[2, 3, 4, 6, 9, 12, 18, 24].map((value) => (
              <option key={value} value={value}>
                {value}
              </option>
            ))}
          </select>
        </div>
        <div className="field">
          <label htmlFor="plan-description">For</label>
          <input
            id="plan-description"
            required
            maxLength={240}
            value={description}
            onChange={(event) => setDescription(event.target.value)}
          />
        </div>
      </div>
      {monthly > 0 && (
        <p className="muted">
          {months} payments of about {usd(monthly.toFixed(2))}, the first due today. No interest.
        </p>
      )}
      {save.isError && (
        <p className="error" role="alert">
          {save.error instanceof ApiError ? save.error.message : 'Unable to create the plan.'}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={save.isPending || !(Number(amount) > 0)}>
          Start plan
        </button>
        <button className="secondary-button" type="button" onClick={close}>
          Cancel
        </button>
      </div>
    </form>
  );
}

function GuarantorButton({
  patientId,
  guarantorId,
  label,
}: {
  patientId: string;
  guarantorId: string | null;
  label: string;
}) {
  const queryClient = useQueryClient();
  const change = useMutation({
    mutationFn: () => setGuarantor(patientId, guarantorId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['family'] }),
  });
  return (
    <>
      <button className="text-button" disabled={change.isPending} onClick={() => change.mutate()}>
        {label}
      </button>
      {change.isError && (
        <p className="error" role="alert">
          {change.error instanceof ApiError ? change.error.message : 'Unable to change who pays.'}
        </p>
      )}
    </>
  );
}

function GuarantorPicker({ patientId, close }: { patientId: string; close: () => void }) {
  const [search, setSearch] = useState('');
  const queryClient = useQueryClient();
  const results = useQuery({
    queryKey: ['patients', search, false, 1],
    queryFn: ({ signal }) => searchPatients(search, false, 1, signal),
    enabled: search.trim().length >= 2,
  });
  const change = useMutation({
    mutationFn: (guarantorId: string) => setGuarantor(patientId, guarantorId),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['family'] });
      close();
    },
  });
  return (
    <div className="sub-form">
      <div className="field">
        <label htmlFor="guarantor-search">Who pays for this patient?</label>
        <input
          id="guarantor-search"
          placeholder="Search by name"
          value={search}
          onChange={(event) => setSearch(event.target.value)}
        />
      </div>
      <ul className="family-list">
        {results.data?.items
          .filter((item) => item.id !== patientId)
          .slice(0, 6)
          .map((item) => (
            <li key={item.id}>
              <span>
                {item.firstName} {item.lastName} <span className="muted">· {item.birthDate}</span>
              </span>
              <button
                className="text-button"
                disabled={change.isPending}
                onClick={() => change.mutate(item.id)}
              >
                Choose
              </button>
            </li>
          ))}
      </ul>
      {change.isError && (
        <p className="error" role="alert">
          {change.error instanceof ApiError ? change.error.message : 'Unable to change who pays.'}
        </p>
      )}
      <button className="secondary-button" onClick={close}>
        Cancel
      </button>
    </div>
  );
}
