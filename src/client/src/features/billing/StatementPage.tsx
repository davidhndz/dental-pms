import { useQuery } from '@tanstack/react-query';
import { Link, useParams } from 'react-router';
import { accountKeys, loadStatement } from './account-api';
import { usd } from './ledger-api';
import { practiceDate } from '../../lib/practice-time';

/**
 * A family statement laid out for paper. "Print or save as PDF" uses the browser's own print dialog, which can also
 * save a PDF, so there is no PDF library to maintain.
 */
export function StatementPage() {
  const { id = '' } = useParams();
  const statement = useQuery({
    queryKey: accountKeys.statement(id),
    queryFn: ({ signal }) => loadStatement(id, signal),
  });

  if (statement.isPending)
    return (
      <main className="statement" role="status">
        Preparing the statement…
      </main>
    );
  if (statement.isError)
    return (
      <main className="statement">
        <p className="error" role="alert">
          Unable to prepare the statement.
        </p>
      </main>
    );

  const data = statement.data;
  return (
    <main className="statement">
      <div className="statement-actions no-print">
        <Link className="back-link" to={`/patients/${id}?tab=billing`}>
          ← Back to the account
        </Link>
        <button className="primary-button" onClick={() => window.print()}>
          Print or save as PDF
        </button>
      </div>
      <header className="statement-header">
        <div>
          <h1>{data.practiceName}</h1>
          <p>{[data.practicePhone, data.practiceEmail].filter(Boolean).join(' · ')}</p>
        </div>
        <div className="statement-meta">
          <h2>Statement</h2>
          <p>Date {data.statementDate}</p>
        </div>
      </header>
      <section className="statement-to">
        <p className="muted">Account holder</p>
        <p>
          <strong>{data.guarantorName}</strong>
          {data.guarantorPhone ? ` · ${data.guarantorPhone}` : ''}
        </p>
      </section>

      <section className="statement-due">
        <div>
          <span>Amount due</span>
          <strong>{usd(data.amountDue)}</strong>
        </div>
        <div>
          <span>Insurance still expected</span>
          <strong>{usd(data.account.insurancePending)}</strong>
        </div>
        <div>
          <span>Account balance</span>
          <strong>{usd(data.account.balance)}</strong>
        </div>
      </section>

      <h3>Activity in the last 90 days</h3>
      {data.activity.length === 0 ? (
        <p className="muted">No activity in the last 90 days.</p>
      ) : (
        <table className="statement-table">
          <thead>
            <tr>
              <th scope="col">Date</th>
              <th scope="col">Patient</th>
              <th scope="col">Description</th>
              <th scope="col">Amount</th>
            </tr>
          </thead>
          <tbody>
            {data.activity.map((line, index) => (
              <tr key={index}>
                <td>{practiceDate(line.at)}</td>
                <td>{line.patient}</td>
                <td>{line.description}</td>
                <td className="amount">{usd(line.amount)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      {data.upcomingInstallments.length > 0 && (
        <>
          <h3>Payment plan installments due</h3>
          <table className="statement-table">
            <tbody>
              {data.upcomingInstallments.map((item, index) => (
                <tr key={index}>
                  <td>{item.due}</td>
                  <td>Installment {item.number}</td>
                  <td>{item.status}</td>
                  <td className="amount">
                    {usd((Number(item.amount) - Number(item.paid)).toFixed(2))}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}

      <h3>Your balance by age</h3>
      <table className="statement-table">
        <thead>
          <tr>
            <th scope="col">0–30 days</th>
            <th scope="col">31–60 days</th>
            <th scope="col">61–90 days</th>
            <th scope="col">Over 90 days</th>
          </tr>
        </thead>
        <tbody>
          <tr>
            <td>{usd(data.account.current)}</td>
            <td>{usd(data.account.days31To60)}</td>
            <td>{usd(data.account.days61To90)}</td>
            <td>{usd(data.account.over90)}</td>
          </tr>
        </tbody>
      </table>

      {data.members.length > 1 && (
        <>
          <h3>By family member</h3>
          <table className="statement-table">
            <tbody>
              {data.members.map((member) => (
                <tr key={member.id}>
                  <td>{member.name}</td>
                  <td className="amount">{usd(member.account.patientPortion)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
      <p className="statement-note">
        Insurance amounts are estimates until the carrier pays. Please call us with any questions
        about this statement.
      </p>
    </main>
  );
}
