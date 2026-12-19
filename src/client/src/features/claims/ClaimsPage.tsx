import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router';
import { z } from 'zod';
import { getJson, post, writeJson } from '../../lib/http';

const claim = z.object({
  id: z.uuid(),
  number: z.string(),
  patientId: z.uuid(),
  patientName: z.string(),
  carrier: z.string(),
  plan: z.string(),
  memberId: z.string(),
  rank: z.string(),
  predetermination: z.boolean(),
  status: z.string(),
  createdAt: z.string(),
  sentAt: z.string().nullable(),
  payerReference: z.string().nullable(),
  attachmentNote: z.string().nullable(),
  fee: z.string(),
  estimate: z.string(),
  paid: z.string().nullable(),
  issues: z.array(z.object({ text: z.string(), blocking: z.boolean() })),
  lines: z.array(
    z.object({
      id: z.uuid(),
      code: z.string(),
      description: z.string(),
      tooth: z.number().nullable(),
      surfaces: z.string(),
      serviceDate: z.string().nullable(),
      fee: z.string(),
      estimate: z.string(),
      paid: z.string().nullable(),
      payerNote: z.string().nullable(),
    }),
  ),
});
const page = z.object({
  summary: z.object({
    drafts: z.number(),
    ready: z.number(),
    sent: z.number(),
    needsReview: z.number(),
    outstandingEstimate: z.string(),
  }),
  claims: z.array(claim),
  clearinghouse: z.string(),
});
const eligibility = z.array(
  z.object({
    patientId: z.uuid(),
    patientName: z.string(),
    carrier: z.string(),
    forDate: z.string(),
    active: z.boolean(),
    summary: z.string(),
    maximumLeft: z.string().nullable(),
    checkedAt: z.string(),
  }),
);

type Claim = z.infer<typeof claim>;
const money = (value: string) =>
  Number(value).toLocaleString(undefined, { style: 'currency', currency: 'USD' });
const tabs = ['Draft', 'Needs review', 'Sent', 'Paid', 'All'] as const;

/** The billing coordinator's claims desk: drafts to check and send, payments to review, and eligibility problems. */
export function ClaimsPage() {
  const queryClient = useQueryClient();
  const [tab, setTab] = useState<(typeof tabs)[number]>('Draft');
  const [notice, setNotice] = useState<string | null>(null);
  const claims = useQuery({
    queryKey: ['claims'],
    queryFn: ({ signal }) => getJson('/claims', page, signal),
  });
  const exceptions = useQuery({
    queryKey: ['eligibility'],
    queryFn: ({ signal }) => getJson('/eligibility', eligibility, signal),
  });
  const refresh = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ['claims'] }),
      queryClient.invalidateQueries({ queryKey: ['eligibility'] }),
    ]);
  const action = useMutation({
    mutationFn: async (run: () => Promise<string>) => run(),
    onSuccess: async (message) => {
      setNotice(message);
      await refresh();
    },
  });
  const counted = <T,>(path: string, body: object, schema: z.ZodType<T>) =>
    writeJson(path, 'POST', body, schema);

  const rows = (claims.data?.claims ?? []).filter((item) => tab === 'All' || item.status === tab);
  return (
    <main className="workspace-content">
      <div className="page-heading">
        <div>
          <h1>Claims</h1>
          <p className="muted">
            Claims queue themselves when insured work is completed. {claims.data?.clearinghouse}
          </p>
        </div>
        <div className="inline-actions">
          <button
            className="primary-button"
            disabled={action.isPending || !claims.data?.summary.ready}
            onClick={() =>
              action.mutate(async () => {
                const result = await counted(
                  '/claims/send',
                  {},
                  z.object({ sent: z.number(), skipped: z.array(z.string()) }),
                );
                return `Sent ${result.sent} claim${result.sent === 1 ? '' : 's'}.${
                  result.skipped.length ? ` Not sent: ${result.skipped.join('; ')}` : ''
                }`;
              })
            }
          >
            Send {claims.data?.summary.ready ?? 0} ready
          </button>
          <button
            className="secondary-button"
            disabled={action.isPending}
            onClick={() =>
              action.mutate(async () => {
                const result = await counted(
                  '/claims/receive',
                  {},
                  z.object({ posted: z.number(), review: z.number() }),
                );
                return `Payments posted automatically: ${result.posted}. To review: ${result.review}.`;
              })
            }
          >
            Check for payments
          </button>
          <button
            className="secondary-button"
            disabled={action.isPending}
            onClick={() =>
              action.mutate(async () => {
                const result = await counted(
                  '/eligibility/run',
                  {},
                  z.object({ checkedCoverages: z.number() }),
                );
                return `Checked ${result.checkedCoverages} coverages for the next two days.`;
              })
            }
          >
            Check eligibility
          </button>
        </div>
      </div>
      {notice && <p role="status">{notice}</p>}
      {action.isError && (
        <p className="error" role="alert">
          {action.error.message}
        </p>
      )}
      {!!exceptions.data?.length && (
        <section className="surface eligibility-exceptions" aria-label="Eligibility problems">
          <h2>Insurance problems before upcoming visits</h2>
          <ul>
            {exceptions.data.map((item) => (
              <li key={`${item.patientId}-${item.carrier}`}>
                <Link to={`/patients/${item.patientId}`}>{item.patientName}</Link>, {item.carrier}:{' '}
                {item.summary} (visit {new Date(`${item.forDate}T12:00:00`).toLocaleDateString()})
              </li>
            ))}
          </ul>
        </section>
      )}
      {claims.data && (
        <dl className="claim-summary">
          <div>
            <dt>Drafts</dt>
            <dd>{claims.data.summary.drafts}</dd>
          </div>
          <div>
            <dt>Ready to send</dt>
            <dd>{claims.data.summary.ready}</dd>
          </div>
          <div>
            <dt>Waiting on payer</dt>
            <dd>{claims.data.summary.sent}</dd>
          </div>
          <div>
            <dt>To review</dt>
            <dd>{claims.data.summary.needsReview}</dd>
          </div>
          <div>
            <dt>Insurance still expected</dt>
            <dd>{money(claims.data.summary.outstandingEstimate)}</dd>
          </div>
        </dl>
      )}
      <div className="segmented">
        {tabs.map((name) => (
          <button key={name} aria-pressed={tab === name} onClick={() => setTab(name)}>
            {name}
          </button>
        ))}
      </div>
      {claims.isPending && <p role="status">Loading claims…</p>}
      {rows.length === 0 && claims.data && <p className="muted">No claims here.</p>}
      <div className="claim-cards">
        {rows.map((item) => (
          <ClaimCard
            key={item.id}
            item={item}
            busy={action.isPending}
            act={(run) => action.mutate(run)}
          />
        ))}
      </div>
    </main>
  );
}

function ClaimCard({
  item,
  busy,
  act,
}: {
  item: Claim;
  busy: boolean;
  act: (run: () => Promise<string>) => void;
}) {
  const [note, setNote] = useState(item.attachmentNote ?? '');
  const empty = z.unknown();
  const ok = async (response: Response, message: string) => {
    if (!response.ok) throw new Error('That did not work. Reload and try again.');
    return message;
  };
  return (
    <article className={`surface claim-card claim-${item.status.replace(' ', '-').toLowerCase()}`}>
      <header>
        <div>
          <strong>
            <Link to={`/patients/${item.patientId}`}>{item.patientName}</Link>
          </strong>
          <span className="muted">
            {' '}
            · {item.number} · {item.carrier} ({item.rank.toLowerCase()}) · member {item.memberId}
            {item.predetermination && ' · predetermination'}
          </span>
        </div>
        <span className="claim-status">{item.status}</span>
      </header>
      <table>
        <thead>
          <tr>
            <th scope="col">Code</th>
            <th scope="col">Procedure</th>
            <th scope="col">Tooth</th>
            <th scope="col">Fee</th>
            <th scope="col">Estimate</th>
            <th scope="col">Paid</th>
          </tr>
        </thead>
        <tbody>
          {item.lines.map((line) => (
            <tr key={line.id}>
              <td>{line.code}</td>
              <td>
                {line.description}
                {line.payerNote && <span className="record-reference">{line.payerNote}</span>}
              </td>
              <td>
                {line.tooth ?? '—'}
                {line.surfaces && ` ${line.surfaces}`}
              </td>
              <td>{money(line.fee)}</td>
              <td>{money(line.estimate)}</td>
              <td
                className={line.paid !== null && line.paid !== line.estimate ? 'claim-short' : ''}
              >
                {line.paid === null ? '—' : money(line.paid)}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {item.issues.length > 0 && (
        <ul className="claim-issues">
          {item.issues.map((issue) => (
            <li key={issue.text} className={issue.blocking ? 'blocking' : ''}>
              {issue.blocking ? 'Fix before sending: ' : 'Check: '}
              {issue.text}
            </li>
          ))}
        </ul>
      )}
      <div className="inline-actions">
        {item.status === 'Draft' && (
          <>
            <input
              aria-label="Attachment note"
              placeholder="Attachment, e.g. Pre-op X-ray attached"
              value={note}
              maxLength={200}
              onChange={(event) => setNote(event.target.value)}
            />
            <button
              className="secondary-button"
              disabled={busy || note === (item.attachmentNote ?? '')}
              onClick={() =>
                act(async () => {
                  await writeJson(`/claims/${item.id}/attachment`, 'PUT', { note }, empty).catch(
                    () => null,
                  );
                  return `Attachment saved on ${item.number}.`;
                })
              }
            >
              Save attachment
            </button>
            <button
              className="primary-button"
              disabled={busy || item.issues.some((issue) => issue.blocking)}
              onClick={() =>
                act(async () => {
                  const result = await writeJson(
                    '/claims/send',
                    'POST',
                    { ids: [item.id] },
                    z.object({ sent: z.number(), skipped: z.array(z.string()) }),
                  );
                  return result.sent
                    ? `Sent ${item.number}.`
                    : `Not sent: ${result.skipped.join('; ')}`;
                })
              }
            >
              Send
            </button>
            <button
              className="text-button"
              disabled={busy}
              onClick={() =>
                act(async () =>
                  ok(await post(`/claims/${item.id}/void`, {}), `Voided ${item.number}.`),
                )
              }
            >
              Void
            </button>
          </>
        )}
        {item.status === 'Needs review' && (
          <button
            className="primary-button"
            disabled={busy}
            onClick={() =>
              act(async () =>
                ok(
                  await post(`/claims/${item.id}/accept`, {}),
                  `Posted ${money(item.paid ?? '0')} from ${item.carrier}. The rest moved to the patient or the secondary plan.`,
                ),
              )
            }
          >
            Accept {money(item.paid ?? '0')} and post
          </button>
        )}
      </div>
    </article>
  );
}
