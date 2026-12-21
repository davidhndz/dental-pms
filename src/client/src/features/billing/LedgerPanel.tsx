import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../lib/http';
import { CardPaymentPanel } from '../payments/CardPaymentPanel';
import { useRequestIds } from '../../lib/use-request-ids';
import {
  getLedger,
  paymentMethod,
  postLedger,
  usd,
  type LedgerEntry,
  type LedgerForm,
} from './ledger-api';

const names = {
  ProcedureCharge: 'Procedure charge',
  Payment: 'Payment',
  DebitAdjustment: 'Debit adjustment',
  CreditAdjustment: 'Credit adjustment',
  PaymentReversal: 'Payment reversal',
};

type Editor = 'payment' | 'card' | 'adjustment' | LedgerEntry;

export function LedgerPanel({ patientId, timezone }: { patientId: string; timezone?: string }) {
  const [page, setPage] = useState(1);
  const [editor, setEditor] = useState<Editor | null>(null);
  const [message, setMessage] = useState('');
  const queryClient = useQueryClient();
  const ledger = useQuery({
    queryKey: ['ledger', patientId, page],
    queryFn: ({ signal }) => getLedger(patientId, page, signal),
  });

  function open(next: Editor) {
    setMessage('');
    setEditor(next);
  }

  return (
    <section className="surface form-surface">
      <div className="section-heading">
        <h2>Patient ledger</h2>
        {!editor && (
          <div className="inline-actions">
            <button className="primary-button" onClick={() => open('payment')}>
              Record payment
            </button>
            <button className="secondary-button" onClick={() => open('card')}>
              Card or pay link
            </button>
            <button className="secondary-button" onClick={() => open('adjustment')}>
              Add adjustment
            </button>
          </div>
        )}
      </div>
      {message && (
        <p className="settings-feedback" role="status">
          {message}
        </p>
      )}
      {ledger.isPending && <p role="status">Loading ledger…</p>}
      {ledger.isError && (
        <p className="error" role="alert">
          Unable to load the ledger.{' '}
          <button className="text-button" onClick={() => void ledger.refetch()}>
            Try again
          </button>
        </p>
      )}
      {ledger.data && (
        <p className="ledger-balance">
          <strong>{usd(ledger.data.balance)}</strong>{' '}
          {ledger.data.balance.startsWith('-') ? 'credit balance' : 'account balance'}
        </p>
      )}
      {editor === 'card' && (
        <CardPaymentPanel
          patientId={patientId}
          onCancel={() => setEditor(null)}
          onDone={async (text) => {
            await Promise.all([
              queryClient.invalidateQueries({ queryKey: ['ledger', patientId] }),
              queryClient.invalidateQueries({ queryKey: ['family'] }),
            ]);
            setPage(1);
            setEditor(null);
            setMessage(text);
          }}
        />
      )}
      {editor && editor !== 'card' && (
        <LedgerEditor
          patientId={patientId}
          editor={editor}
          close={() => setEditor(null)}
          saved={async (text) => {
            await Promise.all([
              queryClient.invalidateQueries({ queryKey: ['ledger', patientId] }),
              queryClient.invalidateQueries({ queryKey: ['dashboard'] }),
              queryClient.invalidateQueries({ queryKey: ['family'] }),
              queryClient.invalidateQueries({ queryKey: ['billing-aging'] }),
            ]);
            setPage(1);
            setEditor(null);
            setMessage(text);
          }}
        />
      )}
      {ledger.data &&
        (ledger.data.entries.length === 0 ? (
          <p className="muted">No transactions recorded.</p>
        ) : (
          <div className="table-scroll">
            <table>
              <thead>
                <tr>
                  <th scope="col">Date</th>
                  <th scope="col">Entry</th>
                  <th scope="col">Recorded by</th>
                  <th scope="col">Amount</th>
                  <th scope="col">Actions</th>
                </tr>
              </thead>
              <tbody>
                {ledger.data.entries.map((item) => (
                  <tr key={item.id}>
                    <td>
                      {new Date(item.transactionAt).toLocaleDateString(undefined, {
                        year: 'numeric',
                        month: 'short',
                        day: 'numeric',
                        timeZone: timezone,
                      })}
                    </td>
                    <td>
                      <strong>{names[item.type]}</strong>
                      <span className="record-reference">
                        {item.description}
                        {item.paymentMethod ? ` · ${item.paymentMethod}` : ''}
                      </span>
                    </td>
                    <td>{item.recordedBy}</td>
                    <td>{usd(item.impact)}</td>
                    <td>
                      {item.canReverse && (
                        <button
                          className="secondary-button"
                          disabled={!!editor}
                          onClick={() => open(item)}
                        >
                          Reverse payment
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ))}
      {(page > 1 || ledger.data?.hasMore) && (
        <div className="pagination">
          <button
            className="secondary-button"
            disabled={page === 1}
            onClick={() => setPage(page - 1)}
          >
            Previous
          </button>
          <button
            className="secondary-button"
            disabled={!ledger.data?.hasMore}
            onClick={() => setPage(page + 1)}
          >
            Next
          </button>
        </div>
      )}
    </section>
  );
}

function LedgerEditor({
  patientId,
  editor,
  close,
  saved,
}: {
  patientId: string;
  editor: Exclude<Editor, 'card'>;
  close: () => void;
  saved: (message: string) => Promise<void>;
}) {
  const ids = useRequestIds();
  const mutation = useMutation({
    mutationFn: (values: LedgerForm) => postLedger(patientId, values, ids.idFor(values)),
    onSuccess: async () =>
      await saved(
        editor === 'payment'
          ? 'Payment recorded.'
          : editor === 'adjustment'
            ? 'Adjustment recorded.'
            : 'Payment reversed.',
      ),
  });

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    const amount = String(data.get('amount') ?? '').trim();
    const reason = String(data.get('reason') ?? '').trim();
    if (editor === 'payment') {
      mutation.mutate({
        action: 'payment',
        amount,
        method: paymentMethod.parse(data.get('method')),
        date: String(data.get('date') ?? '') || null,
      });
    } else if (editor === 'adjustment') {
      mutation.mutate({
        action: 'adjustment',
        amount,
        reason,
        type: data.get('direction') === 'credit' ? 'CreditAdjustment' : 'DebitAdjustment',
      });
    } else {
      mutation.mutate({ action: 'reverse', id: editor.id, reason });
    }
  }

  return (
    <form className="sub-form" onSubmit={submit}>
      <h3>
        {editor === 'payment'
          ? 'Record a payment'
          : editor === 'adjustment'
            ? 'Add a ledger adjustment'
            : `Reverse payment of ${usd(editor.amount)}`}
      </h3>
      <div className="form-grid">
        {typeof editor === 'string' && (
          <div className="field">
            <label htmlFor="ledger-amount">Amount (USD)</label>
            <input
              id="ledger-amount"
              name="amount"
              inputMode="decimal"
              required
              pattern="[0-9]+([.][0-9]{1,2})?"
              maxLength={13}
            />
          </div>
        )}
        {editor === 'payment' && (
          <>
            <div className="field">
              <label htmlFor="ledger-method">Payment method</label>
              <select id="ledger-method" name="method" required>
                {paymentMethod.options.map((method) => (
                  <option key={method}>{method}</option>
                ))}
              </select>
            </div>
            <div className="field">
              <label htmlFor="ledger-date">Payment date (optional)</label>
              <input id="ledger-date" name="date" type="date" />
            </div>
          </>
        )}
        {editor === 'adjustment' && (
          <div className="field">
            <label htmlFor="adjustment-direction">Adjustment direction</label>
            <select id="adjustment-direction" name="direction">
              <option value="credit">Credit · lowers balance</option>
              <option value="debit">Debit · raises balance</option>
            </select>
          </div>
        )}
        {editor !== 'payment' && (
          <div className="field">
            <label htmlFor="ledger-reason">Reason</label>
            <input id="ledger-reason" name="reason" maxLength={240} required />
          </div>
        )}
      </div>
      {mutation.isError && (
        <p className="error" role="alert">
          {mutation.error instanceof ApiError
            ? mutation.error.message
            : 'Unable to record transaction.'}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={mutation.isPending}>
          {mutation.isPending
            ? 'Saving…'
            : editor === 'payment'
              ? 'Save payment'
              : editor === 'adjustment'
                ? 'Save adjustment'
                : 'Confirm reversal'}
        </button>
        <button
          className="secondary-button"
          type="button"
          onClick={close}
          disabled={mutation.isPending}
        >
          Cancel
        </button>
      </div>
    </form>
  );
}
