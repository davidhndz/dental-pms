import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { lazy, Suspense, useState } from 'react';
import { Link } from 'react-router';
import { can, loadSession, STAFF_SESSION_KEY } from '../auth/staff-session';
import { PatientPicker } from '../scheduling/AppointmentEditor';
import {
  discardInboxScan,
  fileInboxScan,
  getScanInbox,
  matchStrength,
  scanInboxKeys,
  simulateScan,
  type InboxItem,
} from './scan-inbox-api';

const ScanViewer = lazy(() => import('../imaging/ScanViewer'));

const when = (iso: string) => DateTime.fromISO(iso).toFormat('MMM d, h:mm a');

/**
 * Scans sent by the intraoral scanners. Clear matches are filed on their own; this page shows the ones that need a
 * person, with the reason in plain words and the likely patients, and a record of what was filed recently.
 */
export function ScanInboxPage() {
  const session = useQuery({
    queryKey: STAFF_SESSION_KEY,
    queryFn: ({ signal }) => loadSession(signal),
  }).data;
  const queryClient = useQueryClient();
  const inbox = useQuery({
    queryKey: scanInboxKeys.all,
    queryFn: ({ signal }) => getScanInbox(signal),
  });
  const refresh = () => queryClient.invalidateQueries({ queryKey: scanInboxKeys.all });
  const simulate = useMutation({ mutationFn: simulateScan, onSuccess: refresh });
  const waiting = inbox.data?.filter((item) => item.status === 'Waiting') ?? [];
  const recent = inbox.data?.filter((item) => item.status !== 'Waiting') ?? [];

  return (
    <main className="workspace-content">
      <div className="page-heading">
        <div>
          <h1>Scan inbox</h1>
          <p>
            Scans from the chairside scanners. Clear matches are filed automatically; the rest wait
            here.
          </p>
        </div>
        {can(session, 'ManagePractice') && (
          <button
            type="button"
            className="secondary-button"
            disabled={simulate.isPending}
            onClick={() => simulate.mutate()}
          >
            {simulate.isPending ? 'Sending…' : 'Simulate a scan'}
          </button>
        )}
      </div>
      {simulate.data && (
        <p role="status" className="form-note">
          {simulate.data.status === 'Filed'
            ? `New scan filed automatically to ${simulate.data.filedPatientName}.`
            : `New scan for "${simulate.data.typedName}" is waiting below.`}
        </p>
      )}
      {simulate.error && (
        <p className="error" role="alert">
          {simulate.error.message}
        </p>
      )}
      {inbox.isPending && <p>Loading…</p>}
      {inbox.error && (
        <p className="error" role="alert">
          {inbox.error.message}
        </p>
      )}

      <section aria-label="Waiting scans">
        <h2 className="section-heading">Needs a person ({waiting.length})</h2>
        {inbox.data && waiting.length === 0 && (
          <p className="empty-state">Nothing waiting. Every scan has been filed.</p>
        )}
        {waiting.map((item) => (
          <WaitingScan key={item.id} item={item} onDone={refresh} />
        ))}
      </section>

      {recent.length > 0 && (
        <section aria-label="Recently filed">
          <h2 className="section-heading">Last two weeks</h2>
          <div className="table-scroll">
            <table>
              <thead>
                <tr>
                  <th>Received</th>
                  <th>Typed on scanner</th>
                  <th>Outcome</th>
                </tr>
              </thead>
              <tbody>
                {recent.map((item) => (
                  <tr key={item.id}>
                    <td>{when(item.receivedAt)}</td>
                    <td>
                      {item.typedName} · {item.arch ?? 'arch not set'}
                    </td>
                    <td>
                      {item.status === 'Discarded' ? (
                        `Discarded by ${item.filedBy ?? 'staff'}`
                      ) : (
                        <>
                          Filed to{' '}
                          <Link to={`/patients/${item.filedPatientId}?tab=chart`}>
                            {item.filedPatientName}
                          </Link>
                          {item.autoFiled ? ' automatically' : ` by ${item.filedBy ?? 'staff'}`}
                        </>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}
    </main>
  );
}

function WaitingScan({ item, onDone }: { item: InboxItem; onDone: () => void }) {
  const [preview, setPreview] = useState(false);
  const [other, setOther] = useState<{ id: string; name: string } | null>(null);
  const [choosing, setChoosing] = useState(false);
  const file = useMutation({
    mutationFn: ({
      patientId,
      appointmentId,
    }: {
      patientId: string;
      appointmentId: string | null;
    }) => fileInboxScan(item, patientId, appointmentId),
    onSuccess: onDone,
  });
  const discard = useMutation({ mutationFn: () => discardInboxScan(item), onSuccess: onDone });
  const busy = file.isPending || discard.isPending;

  return (
    <article className="surface inbox-item" aria-label={`Scan for ${item.typedName}`}>
      <div className="inbox-head">
        <div>
          <strong>{item.typedName}</strong>
          <span className="muted">
            {' '}
            · born{' '}
            {item.typedBirthDate
              ? DateTime.fromISO(item.typedBirthDate).toFormat('MMM d, yyyy')
              : 'not typed'}{' '}
            · {item.arch ?? 'arch not set'} · {item.scannerName} · {when(item.scannedAt)}
          </span>
        </div>
        <button type="button" className="text-button" onClick={() => setPreview((value) => !value)}>
          {preview ? 'Hide 3D' : 'Show 3D'}
        </button>
      </div>
      <p className="inbox-reason">{item.reason}</p>
      {preview && (
        <Suspense fallback={<p>Loading the 3D view…</p>}>
          <ScanViewer
            scanId={`inbox-${item.id}`}
            bytesUrl={`/api/v1/scan-inbox/${item.id}/file`}
            format={item.format}
            sizeBytes={item.sizeBytes}
            markers={[]}
            className="inbox-viewer"
          />
        </Suspense>
      )}
      {item.suggestions.length > 0 && (
        <ul className="record-list inbox-suggestions" aria-label="Suggested patients">
          {item.suggestions.map((suggestion) => (
            <li key={suggestion.patientId}>
              <div>
                <Link to={`/patients/${suggestion.patientId}`}>{suggestion.name}</Link>{' '}
                <span className="muted">
                  #{suggestion.patientNumber} · born{' '}
                  {DateTime.fromISO(suggestion.birthDate).toFormat('MMM d, yyyy')}
                </span>
                <div className="muted">
                  {matchStrength(suggestion.score)}: {suggestion.why}
                  {suggestion.appointmentLabel && ` · visit ${suggestion.appointmentLabel}`}
                </div>
              </div>
              <button
                type="button"
                className="primary-button"
                disabled={busy}
                onClick={() =>
                  file.mutate({
                    patientId: suggestion.patientId,
                    appointmentId: suggestion.appointmentId,
                  })
                }
              >
                File to {suggestion.name.split(' ')[0]}
              </button>
            </li>
          ))}
        </ul>
      )}
      <div className="inline-actions">
        <button
          type="button"
          className="secondary-button"
          disabled={busy}
          onClick={() => setChoosing((value) => !value)}
        >
          Another patient
        </button>
        <button
          type="button"
          className="text-button"
          disabled={busy}
          onClick={() => discard.mutate()}
        >
          Discard
        </button>
      </div>
      {choosing && (
        <div className="sub-form">
          <PatientPicker id={`inbox-pick-${item.id}`} onPick={setOther} />
          {other && (
            <button
              type="button"
              className="primary-button"
              disabled={busy}
              onClick={() => file.mutate({ patientId: other.id, appointmentId: null })}
            >
              File to {other.name}
            </button>
          )}
        </div>
      )}
      {(file.error || discard.error) && (
        <p className="error" role="alert">
          {(file.error ?? discard.error)?.message}
        </p>
      )}
    </article>
  );
}
