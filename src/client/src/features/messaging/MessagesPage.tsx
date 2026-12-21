import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ProposalList } from '../agents/ProposalCard';
import { agentKeys, getOpenProposals } from '../agents/agent-api';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useSearchParams } from 'react-router';
import { ApiError } from '../../lib/http';
import {
  confirmVisit,
  getInbox,
  getThread,
  markRead,
  savePreferences,
  sendMessage,
  sendReminders,
  simulateReply,
} from './messaging-api';
import { practiceFormat } from '../../lib/practice-time';

const stamp = (value: string) =>
  practiceFormat(value, {
    month: 'short',
    day: 'numeric',
    hour: 'numeric',
    minute: '2-digit',
  });

/** One inbox for patient texts, the visits nobody has confirmed yet, and each patient's thread. */
export function MessagesPage() {
  const [params, setParams] = useSearchParams();
  const patientId = params.get('patient');
  const [view, setView] = useState<'threads' | 'unconfirmed'>('threads');
  const queryClient = useQueryClient();
  const suggestions = useQuery({
    queryKey: agentKeys.list('ScheduleChange'),
    queryFn: ({ signal }) => getOpenProposals('ScheduleChange', undefined, signal),
    refetchInterval: 10_000,
  });
  const suggested = new Set(suggestions.data?.map((item) => item.patientId));
  const inbox = useQuery({
    queryKey: ['inbox'],
    queryFn: ({ signal }) => getInbox(signal),
    refetchInterval: 30_000,
  });
  const reminders = useMutation({
    mutationFn: sendReminders,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['inbox'] }),
  });
  const confirm = useMutation({
    mutationFn: (appointmentId: string) => confirmVisit(appointmentId, 'Phone'),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['inbox'] }),
  });

  return (
    <main className="workspace-content">
      <div className="page-heading">
        <div>
          <h1>Messages</h1>
          <p className="muted">
            Texts and emails with patients. Replying C confirms a visit, STOP opts out.
          </p>
        </div>
        <button
          className="secondary-button"
          disabled={reminders.isPending}
          onClick={() => reminders.mutate()}
        >
          {reminders.isPending ? 'Sending…' : 'Send due reminders now'}
        </button>
      </div>
      {reminders.data && (
        <p role="status">
          {reminders.data.sent === 0
            ? 'No reminders were due.'
            : `${reminders.data.sent} reminder${reminders.data.sent === 1 ? '' : 's'} sent.`}
        </p>
      )}
      <div className="messages-layout">
        <section className="surface message-list" aria-label="Conversations">
          <div className="segmented">
            <button aria-pressed={view === 'threads'} onClick={() => setView('threads')}>
              Conversations{inbox.data?.unreadTotal ? ` (${inbox.data.unreadTotal} new)` : ''}
            </button>
            <button aria-pressed={view === 'unconfirmed'} onClick={() => setView('unconfirmed')}>
              Not confirmed ({inbox.data?.unconfirmed.length ?? 0})
            </button>
          </div>
          {inbox.isPending && <p role="status">Loading…</p>}
          {view === 'threads' && (
            <ul>
              {inbox.data?.threads.map((row) => (
                <li key={row.patientId}>
                  <button
                    className={`thread-row${row.patientId === patientId ? ' selected' : ''}${row.unread ? ' unread' : ''}`}
                    onClick={() => setParams({ patient: row.patientId })}
                  >
                    <strong>
                      {row.patientName}
                      {suggested.has(row.patientId) && (
                        <span className="suggestion-tag">Suggestion</span>
                      )}
                    </strong>
                    {row.unread > 0 && <span className="unread-count">{row.unread}</span>}
                    <span className="thread-preview">
                      {row.lastDirection === 'Outbound' ? 'You: ' : ''}
                      {row.lastMessage}
                    </span>
                    <small>{stamp(row.lastAt)}</small>
                  </button>
                </li>
              ))}
              {inbox.data?.threads.length === 0 && <li className="muted">No messages yet.</li>}
            </ul>
          )}
          {view === 'unconfirmed' && (
            <ul>
              {inbox.data?.unconfirmed.map((row) => (
                <li key={row.appointmentId} className="unconfirmed-row">
                  <button
                    className="thread-row"
                    onClick={() => setParams({ patient: row.patientId })}
                  >
                    <strong>{row.patientName}</strong>
                    <span className="thread-preview">
                      {stamp(row.start)} · {row.type} ·{' '}
                      {row.reminded ? 'Reminder sent' : 'No reminder yet'}
                    </span>
                    {row.phone && <small>{row.phone}</small>}
                  </button>
                  <button
                    className="text-button"
                    disabled={confirm.isPending}
                    onClick={() => confirm.mutate(row.appointmentId)}
                  >
                    Confirmed by phone
                  </button>
                </li>
              ))}
              {inbox.data?.unconfirmed.length === 0 && (
                <li className="muted">Everyone in the next two days has confirmed.</li>
              )}
            </ul>
          )}
        </section>
        {patientId ? (
          <ThreadPanel key={patientId} patientId={patientId} />
        ) : (
          <section className="surface thread-panel thread-empty">
            <p className="muted">Choose a conversation to read and reply.</p>
          </section>
        )}
      </div>
    </main>
  );
}

function ThreadPanel({ patientId }: { patientId: string }) {
  const queryClient = useQueryClient();
  const [text, setText] = useState('');
  const [reply, setReply] = useState('');
  const thread = useQuery({
    queryKey: ['thread', patientId],
    queryFn: ({ signal }) => getThread(patientId, signal),
    refetchInterval: 30_000,
  });
  const refresh = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ['thread', patientId] }),
      queryClient.invalidateQueries({ queryKey: ['inbox'] }),
    ]);
  const unread = thread.data?.messages.some((item) => item.unread);
  // Open on the latest message, like any chat, so a new text and its suggestion are in view.
  const bubbles = useRef<HTMLOListElement>(null);
  const count = thread.data?.messages.length ?? 0;
  useEffect(() => {
    const list = bubbles.current;
    if (list) list.scrollTop = list.scrollHeight;
  }, [count]);
  useEffect(() => {
    if (unread)
      void markRead(patientId).then(() => queryClient.invalidateQueries({ queryKey: ['inbox'] }));
  }, [unread, patientId, queryClient]);
  const send = useMutation({
    mutationFn: () => sendMessage(patientId, text.trim(), 'Text'),
    onSuccess: async () => {
      setText('');
      await refresh();
    },
  });
  const simulate = useMutation({
    mutationFn: () => simulateReply(patientId, reply.trim()),
    onSuccess: async () => {
      setReply('');
      await refresh();
    },
  });
  const consent = useMutation({
    mutationFn: (values: { text: boolean; email: boolean }) =>
      savePreferences(patientId, values.text, values.email),
    onSuccess: refresh,
  });
  if (!thread.data) return <section className="surface">Loading…</section>;
  const data = thread.data;
  const blocked = data.preference.textBlocked;

  function submit(event: FormEvent) {
    event.preventDefault();
    if (text.trim()) send.mutate();
  }

  return (
    <section className="surface thread-panel" aria-label={`Messages with ${data.patientName}`}>
      <div className="section-heading">
        <div>
          <h2>
            <Link to={`/patients/${data.patientId}`}>{data.patientName}</Link>
          </h2>
          <p className="muted">
            {data.phone ?? 'No phone'} ·{' '}
            {data.nextVisit
              ? `Next: ${stamp(data.nextVisit.start)} ${data.nextVisit.type}${
                  data.nextVisit.confirmedAt
                    ? ` · confirmed (${data.nextVisit.confirmedVia?.toLowerCase()})`
                    : ' · not confirmed'
                }`
              : 'No visit booked'}
          </p>
        </div>
        <div className="consent-toggles">
          <label>
            <input
              type="checkbox"
              checked={data.preference.textConsent}
              disabled={consent.isPending}
              onChange={(event) =>
                consent.mutate({ text: event.target.checked, email: data.preference.emailConsent })
              }
            />{' '}
            Agreed to texts
          </label>
          <label>
            <input
              type="checkbox"
              checked={data.preference.emailConsent}
              disabled={consent.isPending}
              onChange={(event) =>
                consent.mutate({ text: data.preference.textConsent, email: event.target.checked })
              }
            />{' '}
            Agreed to email
          </label>
        </div>
      </div>
      <ol className="bubbles" ref={bubbles}>
        {data.messages.map((item) => (
          <li key={item.id} className={`bubble ${item.direction === 'Inbound' ? 'in' : 'out'}`}>
            <p>{item.body}</p>
            <small>
              {stamp(item.at)}
              {item.direction === 'Outbound' &&
                ` · ${item.sentBy ?? (item.kind === 'Reminder' ? 'Automatic reminder' : 'Automatic')} · ${item.status.toLowerCase()}`}
              {item.channel === 'Email' && ' · email'}
            </small>
          </li>
        ))}
        {data.messages.length === 0 && (
          <li className="muted">No messages with this patient yet.</li>
        )}
        {/* A change the agent drafted from the patient's text sits right after it in the conversation. */}
        <li className="thread-suggestion">
          <ProposalList kind="ScheduleChange" patientId={patientId} />
        </li>
      </ol>
      <div className="thread-footer">
        {blocked ? (
          <p className="notice">Texting is off: {blocked}</p>
        ) : (
          <form className="composer" onSubmit={submit}>
            <textarea
              aria-label="Message"
              rows={2}
              maxLength={640}
              value={text}
              placeholder="Write a text…"
              onChange={(event) => setText(event.target.value)}
            />
            <button className="primary-button" disabled={send.isPending || !text.trim()}>
              Send text
            </button>
          </form>
        )}
        {(send.error ?? consent.error) && (
          <p className="error" role="alert">
            {(send.error ?? consent.error) instanceof ApiError
              ? (send.error ?? consent.error)?.message
              : 'Unable to save. Try again.'}
          </p>
        )}
        <form
          className="composer simulate"
          onSubmit={(event) => {
            event.preventDefault();
            if (reply.trim()) simulate.mutate();
          }}
        >
          <input
            aria-label="Simulated patient reply"
            value={reply}
            maxLength={640}
            placeholder="Demo: type the patient's reply (try C, STOP or START)"
            onChange={(event) => setReply(event.target.value)}
          />
          <button className="secondary-button" disabled={simulate.isPending || !reply.trim()}>
            Simulate reply
          </button>
        </form>
        <p className="muted small">Sender: {data.sender}</p>
      </div>
    </section>
  );
}
