import { parseTooth, toothLabel } from '../imaging/teeth';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import { useRequestIds } from '../../lib/use-request-ids';
import { usd } from '../billing/ledger-api';
import {
  applicableSurfaces,
  chartHistory,
  conditionLabel,
  findingTitle,
  toothCondition,
} from '../clinical/chart-api';
import type { Appointment } from '../scheduling/schedule-api';
import {
  completeProcedure,
  getCompletion,
  type CompletionChoice,
  type CompletionForm,
} from './completion-api';
import { invalidateTreatment, treatmentCatalog, catalogKey } from './treatment-api';

export function ProcedureCompletionPanel({ visit }: { visit: Appointment }) {
  const [show, setShow] = useState(false);
  const [recorded, setRecorded] = useState(false);
  const query = useQuery({
    queryKey: ['procedure-completion', visit.id],
    queryFn: ({ signal }) => getCompletion(visit.id, signal),
  });
  const choices = query.data?.choices ?? [];

  return (
    <section className="procedure-panel" aria-label="Performed procedures">
      <div className="section-heading">
        <h3>Performed procedures</h3>
        {visit.status === 'InTreatment' && !show && query.isSuccess && (
          <button
            className="primary-button"
            onClick={() => {
              setRecorded(false);
              setShow(true);
            }}
          >
            Record procedure
          </button>
        )}
      </div>
      {query.isPending && <p role="status">Loading procedures…</p>}
      {query.isError && (
        <p className="error" role="alert">
          Unable to load procedures.{' '}
          <button className="text-button" onClick={() => void query.refetch()}>
            Try again
          </button>
        </p>
      )}
      {recorded && (
        <p className="settings-feedback" role="status">
          Procedure recorded.
        </p>
      )}
      {show && visit.status === 'InTreatment' && (
        <CompletionFormPanel
          visit={visit}
          choices={choices}
          close={() => setShow(false)}
          saved={() => {
            setShow(false);
            setRecorded(true);
          }}
        />
      )}
      {query.isSuccess && !query.data.completed.length && (
        <p className="muted">No procedures recorded for this visit.</p>
      )}
      {!!query.data?.completed.length && (
        <ul className="record-list">
          {query.data.completed.map((procedure) => (
            <li key={procedure.id}>
              <strong>{procedure.procedureName}</strong>
              <span className="record-reference">
                {procedure.toothNumber ? `Tooth ${toothLabel(procedure.toothNumber)} · ` : ''}
                {procedure.chargeId ? `Charge posted: ${usd(procedure.fee)}` : 'No charge'}
              </span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function CompletionFormPanel({
  visit,
  choices,
  close,
  saved,
}: {
  visit: Appointment;
  choices: CompletionChoice[];
  close: () => void;
  saved: () => void;
}) {
  const [mode, setMode] = useState<'planned' | 'unplanned'>(
    choices.length ? 'planned' : 'unplanned',
  );
  const [itemId, setItemId] = useState(choices[0]?.id ?? '');
  const [catalogId, setCatalogId] = useState('');
  const [tooth, setTooth] = useState('');
  const [chartMode, setChartMode] = useState('none');
  const ids = useRequestIds();
  const client = useQueryClient();
  const choice = choices.find((item) => item.id === itemId);
  const number = mode === 'planned' ? (choice?.toothNumber ?? null) : (parseTooth(tooth) ?? null);
  const catalog = useQuery({
    queryKey: catalogKey(visit.patientId),
    queryFn: ({ signal }) => treatmentCatalog(signal, visit.patientId),
    enabled: mode === 'unplanned',
  });
  const selected = catalog.data?.find((item) => item.id === catalogId);
  const availableSurfaces =
    number !== null && number >= 1 && number <= 32 ? applicableSurfaces(number) : [];
  const chart = useQuery({
    queryKey: ['chart', visit.patientId, number],
    queryFn: ({ signal }) => chartHistory(visit.patientId, number ?? 1, signal),
    enabled: availableSurfaces.length > 0 && chartMode !== 'none',
  });
  const findings = chart.data?.current.filter((item) => item.toothNumber === number) ?? [];
  const mutation = useMutation({
    mutationFn: (data: CompletionForm) => completeProcedure(visit.id, data, ids.idFor(data)),
    onSuccess: async () => {
      await Promise.all([
        invalidateTreatment(client, visit.patientId),
        client.invalidateQueries({ queryKey: ['ledger', visit.patientId] }),
        client.invalidateQueries({ queryKey: ['procedure-completion', visit.id] }),
      ]);
      saved();
    },
  });

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const fields = new FormData(event.currentTarget);
    const chartChange =
      number !== null && chartMode !== 'none'
        ? {
            confirmed: fields.has('confirm-chart'),
            condition: chartMode === 'resolve' ? undefined : toothCondition.parse(chartMode),
            findingId: String(fields.get('chart-finding') ?? '') || undefined,
            note: String(fields.get('chart-note') ?? '').trim() || undefined,
          }
        : undefined;

    if (mode === 'planned' && choice) {
      mutation.mutate({ item: choice, chartChange });
    } else if (mode === 'unplanned' && selected) {
      mutation.mutate({
        catalogId: selected.id,
        toothNumber: number,
        surfaces: availableSurfaces.filter((surface) => fields.getAll('surface').includes(surface)),
        chartChange,
      });
    }
  }

  return (
    <form className="sub-form" onSubmit={submit}>
      <div className="form-grid">
        <div className="field">
          <label htmlFor="completion-mode">Procedure source</label>
          <select
            id="completion-mode"
            value={mode}
            onChange={(event) => {
              setMode(event.target.value === 'planned' ? 'planned' : 'unplanned');
              setChartMode('none');
            }}
          >
            <option value="planned" disabled={!choices.length}>
              Accepted treatment
            </option>
            <option value="unplanned">Unplanned procedure</option>
          </select>
        </div>
        {mode === 'planned' ? (
          <div className="field">
            <label htmlFor="completion-item">Accepted treatment</label>
            <select
              id="completion-item"
              value={itemId}
              required
              onChange={(event) => {
                setItemId(event.target.value);
                setChartMode('none');
              }}
            >
              {choices.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.procedureName}
                  {item.toothNumber ? ` · Tooth ${toothLabel(item.toothNumber)}` : ''} ·{' '}
                  {usd(item.quotedFee)}
                </option>
              ))}
            </select>
          </div>
        ) : (
          <>
            <div className="field">
              <label htmlFor="completion-catalog">Procedure</label>
              <select
                id="completion-catalog"
                required
                value={catalogId}
                onChange={(event) => setCatalogId(event.target.value)}
              >
                <option value="">Select procedure</option>
                {catalog.data?.map((item) => (
                  <option key={item.id} value={item.id}>
                    {item.code} {item.name} · {usd(item.fee)}
                  </option>
                ))}
              </select>
              {catalog.isError && (
                <p className="error" role="alert">
                  Unable to load the procedure catalog.
                </p>
              )}
            </div>
            <div className="field">
              <label htmlFor="completion-tooth">Tooth (1–32 or A–T)</label>
              <input
                id="completion-tooth"
                type="text"
                maxLength={2}
                pattern="([1-9]|[12][0-9]|3[0-2]|[A-Ta-t])"
                value={tooth}
                required={selected?.requiresTooth}
                onChange={(event) => {
                  setTooth(event.target.value);
                  setChartMode('none');
                }}
              />
            </div>
          </>
        )}
      </div>
      {mode === 'unplanned' && !!availableSurfaces.length && (
        <fieldset key={number}>
          <legend>Surfaces{selected?.requiresSurface ? ' (required)' : ''}</legend>
          <div className="inline-actions">
            {availableSurfaces.map((surface) => (
              <label className="checkbox" key={surface}>
                <input type="checkbox" name="surface" value={surface} />
                {surface}
              </label>
            ))}
          </div>
        </fieldset>
      )}
      {!!availableSurfaces.length && (
        <div className="field">
          <label htmlFor="completion-chart">Confirmed chart change</label>
          <select
            id="completion-chart"
            value={chartMode}
            onChange={(event) => setChartMode(event.target.value)}
          >
            <option value="none">Leave chart as recorded</option>
            <option value="resolve">Resolve a finding</option>
            {toothCondition.options.map((item) => (
              <option key={item} value={item}>
                Record {conditionLabel[item].toLowerCase()}
              </option>
            ))}
          </select>
        </div>
      )}
      {!!availableSurfaces.length && chartMode !== 'none' && (
        <>
          <div className="field">
            <label htmlFor="completion-finding">Current finding</label>
            <select
              id="completion-finding"
              name="chart-finding"
              required={chartMode === 'resolve'}
              defaultValue={choice?.findingId ?? ''}
            >
              <option value="">
                {chartMode === 'resolve' ? 'Select a finding' : 'Add a separate finding'}
              </option>
              {findings.map((item) => (
                <option key={item.id} value={item.id}>
                  {findingTitle(item.condition)}
                  {item.surfaces.length ? ` · ${item.surfaces.join(', ')}` : ''}
                  {item.note ? ` · ${item.note}` : ''}
                </option>
              ))}
            </select>
            {chart.isPending && <span role="status">Loading current findings…</span>}
            {chart.isError && (
              <span className="error" role="alert">
                Unable to load current findings.
              </span>
            )}
          </div>
          <div className="field">
            <label htmlFor="completion-note">Chart note (optional)</label>
            <textarea id="completion-note" name="chart-note" maxLength={1000} rows={2} />
          </div>
          <label className="checkbox">
            <input type="checkbox" name="confirm-chart" required />I confirm this change to the
            dental chart
          </label>
        </>
      )}
      {mutation.isError && (
        <p className="error" role="alert">
          {mutation.error instanceof ApiError
            ? mutation.error.message
            : 'Unable to record the procedure.'}
        </p>
      )}
      <div className="inline-actions">
        <button
          className="primary-button"
          disabled={mutation.isPending || (mode === 'planned' ? !choice : !selected)}
        >
          {mutation.isPending ? 'Saving…' : 'Save completed procedure'}
        </button>
        <button
          className="secondary-button"
          type="button"
          disabled={mutation.isPending}
          onClick={close}
        >
          Cancel
        </button>
      </div>
    </form>
  );
}
