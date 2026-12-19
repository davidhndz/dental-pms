import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import { Odontogram } from './Odontogram';
import {
  applicableSurfaces,
  chartHistory,
  conditionLabel,
  findingTitle,
  recordExam,
  recordFinding,
  toothCondition,
  type Finding,
  type FindingValues,
  type ToothSurface,
} from './chart-api';

export type ChartTreatment = { tooth: number; findingId?: string; surfaces?: ToothSurface[] };

export function ChartPanel({
  patientId,
  active,
  propose,
}: {
  patientId: string;
  active: boolean;
  propose: (source: ChartTreatment) => void;
}) {
  const [tooth, setTooth] = useState(30);
  const [editor, setEditor] = useState<Finding | 'new' | null>(null);
  const queryClient = useQueryClient();
  const chart = useQuery({
    queryKey: ['chart', patientId, tooth],
    queryFn: ({ signal }) => chartHistory(patientId, tooth, signal),
    placeholderData: keepPreviousData,
  });
  const exam = useMutation({
    mutationFn: () => recordExam(patientId, tooth),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['chart', patientId] }),
  });

  if (chart.isPending) return <p role="status">Loading dental chart…</p>;
  if (chart.isError)
    return (
      <div>
        <p role="alert" className="error">
          Unable to load the dental chart.
        </p>
        <button className="secondary-button" onClick={() => void chart.refetch()}>
          Try again
        </button>
      </div>
    );

  const examined = new Map(chart.data.examined.map((item) => [item.number, item.examinedAt]));
  const teeth = Array.from({ length: 32 }, (_, index) => {
    const number = index + 1;
    const treatments = chart.data.treatments.filter((item) => item.number === number);
    return {
      number,
      examined: examined.has(number),
      findings: chart.data.current
        .filter((item) => item.toothNumber === number)
        .map((item) => findingTitle(item.condition)),
      planned: treatments
        .filter((item) => item.status !== 'Completed')
        .map((item) => item.procedureName),
      completed: treatments
        .filter((item) => item.status === 'Completed')
        .map((item) => item.procedureName),
    };
  });

  return (
    <section className="surface form-surface">
      <h2>Dental chart</h2>
      <Odontogram
        teeth={teeth}
        selected={tooth}
        onSelect={(number) => {
          setEditor(null);
          exam.reset();
          setTooth(number);
        }}
      />
      {chart.isPlaceholderData ? (
        <p role="status">Loading tooth {tooth}…</p>
      ) : (
        <>
          <div className="section-heading">
            <h3>Tooth {tooth}</h3>
            {active && !editor && (
              <div className="inline-actions">
                <button
                  className="secondary-button"
                  onClick={() => exam.mutate()}
                  disabled={exam.isPending}
                >
                  {exam.isPending ? 'Recording…' : 'Mark examined'}
                </button>
                <button className="primary-button" onClick={() => setEditor('new')}>
                  Add finding
                </button>
                <button className="secondary-button" onClick={() => propose({ tooth })}>
                  Propose treatment
                </button>
              </div>
            )}
          </div>
          <p className="muted">
            {examined.has(tooth)
              ? `Last examined ${new Date(examined.get(tooth) ?? '').toLocaleString()}`
              : 'No examination recorded for this tooth.'}
          </p>
          {exam.isError && (
            <p className="error" role="alert">
              {exam.error instanceof ApiError
                ? exam.error.message
                : 'Unable to record the examination.'}
            </p>
          )}
          {editor && (
            <FindingEditor
              patientId={patientId}
              tooth={tooth}
              finding={editor === 'new' ? undefined : editor}
              close={() => setEditor(null)}
            />
          )}
          {!chart.data.history.length && <p className="muted">No findings recorded.</p>}
          <ul className="record-list">
            {chart.data.history.map((item) => (
              <li key={item.id}>
                <div className="section-heading">
                  <strong>{findingTitle(item.condition)}</strong>
                  <span className="record-reference">
                    {item.resolved ? 'Resolved' : item.current ? 'Current' : 'Superseded'}
                  </span>
                </div>
                {!!item.surfaces.length && <p>{item.surfaces.join(', ')}</p>}
                {item.note && <p className="record-text">{item.note}</p>}
                <p className="record-reference">
                  {item.author} · {new Date(item.recordedAt).toLocaleString()}
                </p>
                {item.current && active && !editor && (
                  <div className="inline-actions">
                    <button className="secondary-button" onClick={() => setEditor(item)}>
                      Amend finding
                    </button>
                    <button
                      className="text-button"
                      onClick={() =>
                        propose({ tooth, findingId: item.id, surfaces: item.surfaces })
                      }
                    >
                      Propose from finding
                    </button>
                  </div>
                )}
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}

function FindingEditor({
  patientId,
  tooth,
  finding,
  close,
}: {
  patientId: string;
  tooth: number;
  finding?: Finding;
  close: () => void;
}) {
  const [condition, setCondition] = useState<Finding['condition']>(
    finding ? finding.condition : null,
  );
  const [resolved, setResolved] = useState(false);
  const queryClient = useQueryClient();
  const mutation = useMutation({
    mutationFn: (values: FindingValues) => recordFinding(patientId, values, finding?.id),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['chart', patientId] });
      close();
    },
  });
  const allowSurfaces = condition !== 'Crown' && condition !== 'Missing';

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    mutation.mutate({
      toothNumber: tooth,
      condition: resolved && finding ? finding.condition : condition,
      surfaces:
        resolved && finding
          ? finding.surfaces
          : allowSurfaces
            ? applicableSurfaces(tooth).filter((surface) =>
                data.getAll('surface').includes(surface),
              )
            : [],
      note: String(data.get('note') ?? '').trim() || null,
      resolved,
    });
  }

  return (
    <form className="sub-form" onSubmit={submit}>
      <h3>{finding ? 'Amend finding' : 'New finding'}</h3>
      {finding && (
        <label className="checkbox">
          <input
            type="checkbox"
            checked={resolved}
            onChange={(event) => setResolved(event.target.checked)}
          />{' '}
          Resolve finding
        </label>
      )}
      <div className="field">
        <label htmlFor="finding-condition">Condition</label>
        <select
          id="finding-condition"
          disabled={resolved}
          value={(resolved && finding ? finding.condition : condition) ?? ''}
          onChange={(event) =>
            setCondition(event.target.value ? toothCondition.parse(event.target.value) : null)
          }
        >
          <option value="">No condition (note only)</option>
          {toothCondition.options.map((item) => (
            <option key={item} value={item}>
              {conditionLabel[item]}
            </option>
          ))}
        </select>
      </div>
      {allowSurfaces && !resolved && (
        <fieldset>
          <legend>Surfaces</legend>
          <div className="inline-actions">
            {applicableSurfaces(tooth).map((surface) => (
              <label className="checkbox" key={surface}>
                <input
                  type="checkbox"
                  name="surface"
                  value={surface}
                  defaultChecked={finding?.surfaces.includes(surface)}
                />
                {surface}
              </label>
            ))}
          </div>
        </fieldset>
      )}
      <div className="field">
        <label htmlFor="finding-note">Note</label>
        <textarea
          id="finding-note"
          name="note"
          maxLength={1000}
          rows={3}
          required={!condition && !resolved}
          placeholder="What you see on this tooth"
          defaultValue={finding?.note ?? ''}
        />
      </div>
      {mutation.isError && (
        <p className="error" role="alert">
          {mutation.error instanceof ApiError
            ? mutation.error.message
            : 'Unable to save the finding.'}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={mutation.isPending}>
          {mutation.isPending ? 'Saving…' : 'Save finding'}
        </button>
        <button className="secondary-button" type="button" onClick={close}>
          Cancel
        </button>
      </div>
    </form>
  );
}
