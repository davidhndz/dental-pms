import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { useState } from 'react';
import { ApiError } from '../../lib/http';
import { getScheduleOptions } from '../scheduling/schedule-api';
import { displayAppointmentDate, displayTime } from '../scheduling/schedule-time';
import { invalidateTreatment, type TreatmentItem } from '../treatments/treatment-api';
import { productionKey } from '../manufacturing/production-api';
import { imagingKeys, listScans } from '../imaging/imaging-api';
import { confirmOrder, planOrder, type OrderConfirmation, type OrderPlan } from './order-api';

const chips = [
  { label: 'As soon as possible', days: null },
  { label: 'In 1 week', days: 7 },
  { label: 'In 2 weeks', days: 14 },
] as const;

export function ApplianceOrderPanel({
  patientId,
  item,
  close,
}: {
  patientId: string;
  item: TreatmentItem;
  close: () => void;
}) {
  const queryClient = useQueryClient();
  const options = useQuery({
    queryKey: ['schedule-options'],
    queryFn: ({ signal }) => getScheduleOptions(signal),
  });
  const zone = options.data?.timezone ?? 'UTC';
  // Orders use a scan already on the patient's record (from the chairside scanner or the scan inbox), newest first.
  const scans = useQuery({
    queryKey: imagingKeys.scans(patientId),
    queryFn: ({ signal }) => listScans(patientId, signal),
  });
  const onRecord = [...(scans.data ?? [])].sort((a, b) => b.uploadedAt.localeCompare(a.uploadedAt));
  const [pickedScan, setPickedScan] = useState('');
  const scan = onRecord.find((item) => item.id === pickedScan) ?? onRecord[0] ?? null;
  const [neededDate, setNeededDate] = useState('');
  const [plan, setPlan] = useState<OrderPlan | null>(null);
  const [choice, setChoice] = useState(0);
  const [acceptRisk, setAcceptRisk] = useState(false);
  const [notice, setNotice] = useState('');
  const [done, setDone] = useState<OrderConfirmation | null>(null);

  function neededBy() {
    if (!neededDate) return undefined;
    // End of the practice day on the chosen date, with an explicit offset.
    return DateTime.fromISO(neededDate, { zone }).set({ hour: 17 }).toISO() ?? undefined;
  }

  const planning = useMutation({
    mutationFn: () => {
      if (!scan) throw new Error('This patient has no scan on record yet.');
      return planOrder({ treatmentItemId: item.id, scanId: scan.id, neededBy: neededBy() });
    },
    onSuccess: (result) => {
      setPlan(result);
      setChoice(0);
      setAcceptRisk(false);
    },
  });
  const confirm = useMutation({
    mutationFn: () => {
      if (!plan) throw new Error('Plan the order first.');
      return confirmOrder(plan.id, { deliveryIndex: choice, acceptRisk });
    },
    onSuccess: async (result) => {
      setDone(result);
      await Promise.all([
        invalidateTreatment(queryClient, patientId),
        queryClient.invalidateQueries({ queryKey: productionKey }),
      ]);
    },
    onError: (error) => {
      if (error instanceof ApiError && error.code === 'STALE_PROPOSAL') {
        setNotice('Availability changed while you were reviewing, so the plan was refreshed.');
        planning.mutate();
      }
    },
  });

  if (done) {
    return (
      <section className="panel order-panel" aria-label="Order appliance">
        <h3>{item.procedureName} ordered</h3>
        <p role="status">
          Ready {displayAppointmentDate(done.readyAt, zone)}. Fitting visit booked for{' '}
          {displayAppointmentDate(done.fittingStart, zone)}.
        </p>
        <button className="secondary-button" type="button" onClick={close}>
          Done
        </button>
      </section>
    );
  }

  const error = [planning, confirm].find(
    (mutation) =>
      mutation.isError &&
      !(
        mutation === confirm &&
        mutation.error instanceof ApiError &&
        mutation.error.code === 'STALE_PROPOSAL'
      ),
  )?.error;

  return (
    <section className="panel order-panel" aria-label="Order appliance">
      <h3>Order {item.procedureName}</h3>
      <p className="muted">
        Pick the scan and when it is needed. The system plans the printing and the fitting visit.
      </p>
      <div className="order-fields">
        <div className="field">
          <label htmlFor={`scan-${item.id}`}>Scan</label>
          {scans.isPending ? (
            <span role="status">Loading scans…</span>
          ) : onRecord.length === 0 ? (
            <p className="muted" role="status">
              No scan on this patient's record yet. Scans arrive from the chairside scanner through
              the scan inbox.
            </p>
          ) : (
            <select
              id={`scan-${item.id}`}
              value={scan?.id ?? ''}
              onChange={(event) => {
                setPickedScan(event.target.value);
                setPlan(null);
              }}
            >
              {onRecord.map((entry) => (
                <option key={entry.id} value={entry.id}>
                  {entry.arch ? `${entry.arch[0].toUpperCase()}${entry.arch.slice(1)} · ` : ''}
                  {DateTime.fromISO(entry.uploadedAt).setZone(zone).toFormat('LLL d, yyyy')} ·{' '}
                  {entry.fileName}
                </option>
              ))}
            </select>
          )}
        </div>
        <div className="field">
          <label htmlFor={`needed-${item.id}`}>Needed by (optional)</label>
          <input
            id={`needed-${item.id}`}
            type="date"
            value={neededDate}
            min={DateTime.now().setZone(zone).toISODate() ?? undefined}
            onChange={(event) => {
              setNeededDate(event.target.value);
              setPlan(null);
            }}
          />
          <div className="chip-row">
            {chips.map((chip) => (
              <button
                key={chip.label}
                type="button"
                className="text-button"
                onClick={() => {
                  setNeededDate(
                    chip.days === null
                      ? ''
                      : (DateTime.now().setZone(zone).plus({ days: chip.days }).toISODate() ?? ''),
                  );
                  setPlan(null);
                }}
              >
                {chip.label}
              </button>
            ))}
          </div>
        </div>
      </div>
      <div className="form-actions">
        <button
          className="primary-button"
          type="button"
          disabled={!scan || planning.isPending}
          onClick={() => {
            setNotice('');
            planning.mutate();
          }}
        >
          {planning.isPending ? 'Planning…' : plan ? 'Plan again' : 'Plan order'}
        </button>
        <button className="secondary-button" type="button" onClick={close}>
          Cancel
        </button>
      </div>
      {notice && (
        <p className="muted" role="status">
          {notice}
        </p>
      )}
      {error && (
        <p className="error" role="alert">
          {error instanceof ApiError ? error.message : 'Something went wrong. Try again.'}
        </p>
      )}
      {plan && (
        <PlanCard
          plan={plan}
          zone={zone}
          choice={choice}
          setChoice={setChoice}
          acceptRisk={acceptRisk}
          setAcceptRisk={setAcceptRisk}
          recordsAcceptance={item.status === 'Proposed'}
          confirming={confirm.isPending}
          confirm={() => confirm.mutate()}
        />
      )}
    </section>
  );
}

function PlanCard({
  plan,
  zone,
  choice,
  setChoice,
  acceptRisk,
  setAcceptRisk,
  recordsAcceptance,
  confirming,
  confirm,
}: {
  plan: OrderPlan;
  zone: string;
  choice: number;
  setChoice: (value: number) => void;
  acceptRisk: boolean;
  setAcceptRisk: (value: boolean) => void;
  recordsAcceptance: boolean;
  confirming: boolean;
  confirm: () => void;
}) {
  const ready = plan.production !== null && plan.delivery.length > 0;
  return (
    <div className="plan-card" aria-label="Order plan">
      <p className="plan-summary">{plan.summary}</p>
      {plan.risk && (
        <p className="plan-risk" role="alert">
          {plan.risk}
        </p>
      )}
      {plan.production && (
        <ol className="plan-stages">
          {plan.production.stages.map((stage) => (
            <li key={stage.name}>
              <strong>{stage.name}</strong> {displayTime(stage.start, zone)}–
              {displayTime(stage.end, zone)}
              <span className="record-reference"> {stage.resource}</span>
            </li>
          ))}
        </ol>
      )}
      {plan.delivery.length > 0 && (
        <fieldset className="plan-fittings">
          <legend>Fitting visit</legend>
          {plan.delivery.map((slot, index) => (
            <label key={slot.start + slot.providerId}>
              <input
                type="radio"
                name="fitting"
                checked={choice === index}
                onChange={() => setChoice(index)}
              />{' '}
              {displayAppointmentDate(slot.start, zone)} · {slot.providerName} ·{' '}
              {slot.operatoryName}
            </label>
          ))}
        </fieldset>
      )}
      {plan.risk && ready && (
        <label className="plan-acknowledge">
          <input
            type="checkbox"
            checked={acceptRisk}
            onChange={(event) => setAcceptRisk(event.target.checked)}
          />{' '}
          I understand and want to proceed anyway
        </label>
      )}
      {ready && (
        <>
          {recordsAcceptance && (
            <p className="muted">Confirming records that the patient accepted this treatment.</p>
          )}
          <button
            className="primary-button"
            type="button"
            disabled={confirming || (plan.risk !== null && !acceptRisk)}
            onClick={confirm}
          >
            {confirming ? 'Confirming…' : 'Confirm order'}
          </button>
        </>
      )}
    </div>
  );
}
