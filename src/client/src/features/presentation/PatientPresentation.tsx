import { toothLabel } from '../imaging/teeth';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CheckCircle2, X } from 'lucide-react';
import { lazy, Suspense, useMemo, useState } from 'react';
import { Link, useParams } from 'react-router';
import { ApiError } from '../../lib/http';
import { conditionLabel } from '../clinical/chart-api';
import { imagingKeys, listMarkers, listScans } from '../imaging/imaging-api';
import { scanFormat, type ConditionName } from '../imaging/scan-math';
import { productionKey } from '../manufacturing/production-api';
import { invalidateTreatment } from '../treatments/treatment-api';
import { OptionCard } from './OptionCard';
import {
  acceptPresentation,
  declinePresentation,
  defaultKind,
  getPresentation,
  presentationKeys,
  usd,
  type Choice,
  type OptionKind,
  type Presentation,
} from './presentation-api';
import { SignaturePad } from './SignaturePad';

const ScanViewer = lazy(() => import('../imaging/ScanViewer'));

/** The chairside screen the patient looks at. Large type, no practice software around it. */
export function PatientPresentationPage() {
  const { id = '', presentationId = '' } = useParams();
  const presentation = useQuery({
    queryKey: presentationKeys.one(presentationId),
    queryFn: ({ signal }) => getPresentation(presentationId, signal),
  });

  return (
    <div className="present-page">
      <header className="present-header">
        <span className="present-brand">Your treatment options</span>
        <Link
          className="present-exit"
          to={`/patients/${id}`}
          aria-label="Back to the patient record"
        >
          <X size={18} aria-hidden="true" /> Done
        </Link>
      </header>
      {presentation.isPending && (
        <p className="present-message" role="status">
          Loading…
        </p>
      )}
      {presentation.isError && (
        <p className="present-message error" role="alert">
          Unable to open this presentation.
        </p>
      )}
      {presentation.data && (
        <PresentationBody key={presentation.data.version} presentation={presentation.data} />
      )}
    </div>
  );
}

function PresentationBody({ presentation }: { presentation: Presentation }) {
  const queryClient = useQueryClient();
  const items = presentation.content.items;
  const [choices, setChoices] = useState<Record<string, { kind: OptionKind; months: number }>>(() =>
    Object.fromEntries(
      items.map((item) => [item.treatmentItemId, { kind: defaultKind(item.options), months: 0 }]),
    ),
  );
  const [active, setActive] = useState(0);
  const [name, setName] = useState('');
  const [signature, setSignature] = useState<string | null>(null);
  const [notice, setNotice] = useState<string>();
  const decided = presentation.status === 'Accepted' || presentation.status === 'Declined';
  const ready = presentation.status === 'Presented';

  const accept = useMutation({
    mutationFn: () => {
      const list: Choice[] = items.map((item) => ({
        treatmentItemId: item.treatmentItemId,
        kind: choices[item.treatmentItemId].kind,
        months: choices[item.treatmentItemId].months,
        fittingIndex: 0,
      }));
      return acceptPresentation(presentation, list, name.trim(), signature ?? '');
    },
    onSuccess: async (next) => {
      queryClient.setQueryData(presentationKeys.one(next.id), next);
      await Promise.all([
        invalidateTreatment(queryClient, presentation.patientId),
        queryClient.invalidateQueries({ queryKey: presentationKeys.list(presentation.patientId) }),
        queryClient.invalidateQueries({ queryKey: productionKey }),
      ]);
    },
    onError: async (error) => {
      if (
        error instanceof ApiError &&
        (error.code === 'READY_TIME_CHANGED' || error.code === 'SAME_DAY_UNAVAILABLE')
      ) {
        setNotice(error.message);
        await queryClient.invalidateQueries({ queryKey: presentationKeys.one(presentation.id) });
      }
    },
  });
  const decline = useMutation({
    mutationFn: () => declinePresentation(presentation),
    onSuccess: (next) => queryClient.setQueryData(presentationKeys.one(next.id), next),
  });

  const totals = useMemo(() => {
    let today = 0;
    let monthly = 0;
    for (const item of items) {
      const choice = choices[item.treatmentItemId];
      const option = item.options.find((entry) => entry.kind === choice.kind);
      if (!option?.estimate) continue;
      const plan = option.payments.find((payment) => payment.months === choice.months);
      if (plan && plan.months > 0) monthly += plan.monthly;
      else today += option.estimate.patientPays;
    }
    return { today, monthly };
  }, [choices, items]);

  const current = items[active];
  const outcomes = new Map(
    (presentation.choices ?? []).map((choice) => [choice.treatmentItemId, choice]),
  );
  const canAccept = ready && name.trim().length >= 2 && !!signature && !accept.isPending;

  return (
    <main className="present-body">
      <div className="present-visual">
        {presentation.scanId ? (
          <PresentationScan
            patientId={presentation.patientId}
            scanId={presentation.scanId}
            tooth={current?.toothNumber ?? null}
            findingId={current?.findingId ?? null}
            teeth={items.map((item) => ({ tooth: item.toothNumber, findingId: item.findingId }))}
          />
        ) : (
          <div className="present-noscan muted">No scan was attached to this visit.</div>
        )}
        {items.length > 1 && (
          <nav className="present-steps" aria-label="Treatments">
            {items.map((item, index) => (
              <button
                key={item.treatmentItemId}
                type="button"
                aria-pressed={index === active}
                onClick={() => setActive(index)}
              >
                {item.toothNumber ? `Tooth ${toothLabel(item.toothNumber)}` : item.procedure}
              </button>
            ))}
          </nav>
        )}
      </div>
      <div className="present-content">
        {presentation.status === 'Draft' && (
          <p className="alert-banner" role="status">
            The doctor has not approved this presentation yet.
          </p>
        )}
        {notice && (
          <p className="alert-banner" role="alert">
            {notice}
          </p>
        )}
        {current && (
          <article className="present-item" aria-label={current.headline}>
            <p className="present-eyebrow">
              {current.procedure}
              {current.condition
                ? ` · ${conditionLabel[current.condition as ConditionName] ?? current.condition}`
                : ''}
            </p>
            <h1>{current.headline}</h1>
            <p className="present-explanation">{current.explanation}</p>
            {current.whyNow && <p className="present-why">{current.whyNow}</p>}
            {outcomes.get(current.treatmentItemId) ? (
              <p className="present-outcome">
                <CheckCircle2 size={20} aria-hidden="true" />{' '}
                {outcomes.get(current.treatmentItemId)?.outcome}
                {outcomes.get(current.treatmentItemId)?.paymentLabel
                  ? ` · ${outcomes.get(current.treatmentItemId)?.paymentLabel}`
                  : ''}
              </p>
            ) : (
              <div className="option-grid" role="group" aria-label="Choices">
                {current.options.map((option) => (
                  <OptionCard
                    key={option.kind}
                    option={option}
                    selected={choices[current.treatmentItemId].kind === option.kind}
                    months={choices[current.treatmentItemId].months}
                    disabled={decided}
                    onSelect={() =>
                      setChoices((all) => ({
                        ...all,
                        [current.treatmentItemId]: { kind: option.kind, months: 0 },
                      }))
                    }
                    onMonths={(months) =>
                      setChoices((all) => ({
                        ...all,
                        [current.treatmentItemId]: { ...all[current.treatmentItemId], months },
                      }))
                    }
                  />
                ))}
              </div>
            )}
            {items.length > 1 && active < items.length - 1 && (
              <button
                type="button"
                className="secondary-button"
                onClick={() => setActive(active + 1)}
              >
                Next treatment
              </button>
            )}
          </article>
        )}
        <section className="present-summary" aria-label="Summary">
          <p>{presentation.content.summary}</p>
          <ul className="present-caveats">
            {presentation.content.caveats.map((caveat) => (
              <li key={caveat}>{caveat}</li>
            ))}
            <li>
              Estimate only, not a guarantee of benefits. It uses the insurance plan on file; the
              carrier decides what it pays.
            </li>
          </ul>
        </section>
        {presentation.status === 'Accepted' ? (
          <section className="present-done" aria-label="Accepted">
            <h2>
              <CheckCircle2 size={22} aria-hidden="true" /> All set, {presentation.signatureName}
            </h2>
            <ul>
              {items.map((item) => (
                <li key={item.treatmentItemId}>
                  <strong>{item.procedure}</strong>:{' '}
                  {outcomes.get(item.treatmentItemId)?.outcome ?? 'Recorded'}
                </li>
              ))}
            </ul>
          </section>
        ) : presentation.status === 'Declined' ? (
          <section className="present-done" aria-label="Declined">
            <h2>No decision today</h2>
            <p className="muted">Nothing was booked. The treatments stay in the plan for later.</p>
          </section>
        ) : (
          <section className="present-sign" aria-label="Sign to accept">
            <div className="present-total">
              <span>
                Due today <strong>{usd(totals.today)}</strong>
              </span>
              {totals.monthly > 0 && (
                <span>
                  Then about <strong>{usd(totals.monthly)}</strong> a month
                </span>
              )}
            </div>
            <label className="field">
              <span>Your name</span>
              <input
                value={name}
                maxLength={100}
                autoComplete="off"
                onChange={(event) => setName(event.target.value)}
              />
            </label>
            <SignaturePad onChange={setSignature} disabled={!ready} />
            <div className="inline-actions">
              <button
                type="button"
                className="primary-button present-accept"
                disabled={!canAccept}
                aria-busy={accept.isPending}
                onClick={() => {
                  setNotice(undefined);
                  accept.mutate();
                }}
              >
                {accept.isPending ? 'Booking…' : 'Accept and book'}
              </button>
              <button
                type="button"
                className="secondary-button"
                disabled={!ready || decline.isPending}
                onClick={() => decline.mutate()}
              >
                Not today
              </button>
            </div>
            {accept.isError && !notice && (
              <p className="error" role="alert">
                {accept.error instanceof ApiError
                  ? accept.error.message
                  : 'Unable to accept right now.'}
              </p>
            )}
          </section>
        )}
      </div>
    </main>
  );
}

function PresentationScan({
  patientId,
  scanId,
  tooth,
  findingId,
  teeth,
}: {
  patientId: string;
  scanId: string;
  tooth: number | null;
  findingId: string | null;
  teeth: { tooth: number | null; findingId: string | null }[];
}) {
  const scans = useQuery({
    queryKey: imagingKeys.scans(patientId),
    queryFn: ({ signal }) => listScans(patientId, signal),
  });
  const markers = useQuery({
    queryKey: imagingKeys.markers(scanId),
    queryFn: ({ signal }) => listMarkers(scanId, signal),
  });
  const scan = scans.data?.find((item) => item.id === scanId);
  const relevant = useMemo(
    () =>
      (markers.data ?? []).filter((marker) =>
        teeth.some(
          (entry) => entry.findingId === marker.findingId || entry.tooth === marker.toothNumber,
        ),
      ),
    [markers.data, teeth],
  );
  const focus =
    relevant.find((marker) => marker.findingId === findingId)?.id ??
    relevant.find((marker) => marker.toothNumber === tooth)?.id ??
    null;

  if (!scan)
    return (
      <div className="present-noscan muted">
        {scans.isPending ? 'Loading scan…' : 'Scan unavailable.'}
      </div>
    );
  return (
    <Suspense fallback={<div className="scan-viewer scan-loading">Loading 3D viewer…</div>}>
      <ScanViewer
        className="present-viewer"
        scanId={scan.id}
        format={scanFormat(scan.fileName) ?? 'stl'}
        sizeBytes={scan.sizeBytes}
        markers={relevant.map((marker) => ({
          id: marker.id,
          point: marker.point,
          normal: marker.normal,
          condition: marker.condition,
          label: toothLabel(marker.toothNumber),
          title: `Tooth ${toothLabel(marker.toothNumber)}`,
        }))}
        focusId={focus}
        autoRotate={!focus}
      />
    </Suspense>
  );
}
