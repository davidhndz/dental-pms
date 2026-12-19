import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { z } from 'zod';
import { ApiError, getJson, writeJson } from '../../lib/http';
import { roleLabels, STAFF_SESSION_KEY, loadSession } from './staff-session';

const status = z.object({ enabled: z.boolean(), recoveryCodesLeft: z.number() });
const setupResult = z.object({ key: z.string(), uri: z.string() });
const enabledResult = z.object({ enabled: z.boolean(), recoveryCodes: z.array(z.string()) });

/** The signed-in person's own account: roles, and turning the authenticator app on or off. */
export function AccountPage() {
  const queryClient = useQueryClient();
  const session = useQuery({
    queryKey: STAFF_SESSION_KEY,
    queryFn: ({ signal }) => loadSession(signal),
  });
  const mfa = useQuery({
    queryKey: ['mfa'],
    queryFn: ({ signal }) => getJson('/auth/mfa', status, signal),
  });
  const [setup, setSetup] = useState<z.infer<typeof setupResult> | null>(null);
  const [codes, setCodes] = useState<string[]>([]);
  const [code, setCode] = useState('');
  const refresh = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ['mfa'] }),
      queryClient.invalidateQueries({ queryKey: STAFF_SESSION_KEY }),
    ]);
  const start = useMutation({
    mutationFn: () => writeJson('/auth/mfa/setup', 'POST', {}, setupResult),
    onSuccess: setSetup,
  });
  const enable = useMutation({
    mutationFn: () => writeJson('/auth/mfa/enable', 'POST', { code }, enabledResult),
    onSuccess: async (result) => {
      setCodes(result.recoveryCodes);
      setSetup(null);
      setCode('');
      await refresh();
    },
  });
  const disable = useMutation({
    mutationFn: () =>
      writeJson('/auth/mfa/disable', 'POST', { code }, z.object({ enabled: z.boolean() })),
    onSuccess: async () => {
      setCode('');
      setCodes([]);
      await refresh();
    },
  });
  const failure = [start, enable, disable].find((item) => item.isError)?.error;

  function submit(event: FormEvent) {
    event.preventDefault();
    if (mfa.data?.enabled) disable.mutate();
    else enable.mutate();
  }

  return (
    <main className="workspace-content">
      <section className="surface form-surface account-security">
        <h1>Your account</h1>
        {session.data && (
          <p className="muted">
            {session.data.name} · {session.data.roles.map((role) => roleLabels[role]).join(', ')}
          </p>
        )}
        <h2>Authenticator app</h2>
        {mfa.isPending && <p role="status">Loading…</p>}
        {mfa.data && (
          <p>
            {mfa.data.enabled
              ? `On. Signing in needs your password and a code from the app. ${mfa.data.recoveryCodesLeft} recovery codes left.`
              : 'Off. Turn it on so a stolen password alone cannot open patient records.'}
          </p>
        )}
        {codes.length > 0 && (
          <div className="recovery-codes" role="status">
            <p>
              <strong>Save these recovery codes.</strong> Each works once if you lose your phone.
              They will not be shown again.
            </p>
            <ul>
              {codes.map((item) => (
                <li key={item}>
                  <code>{item}</code>
                </li>
              ))}
            </ul>
          </div>
        )}
        {mfa.data && !mfa.data.enabled && !setup && (
          <button
            className="primary-button"
            disabled={start.isPending}
            onClick={() => start.mutate()}
          >
            Set up authenticator app
          </button>
        )}
        {setup && (
          <div className="sub-form">
            <p>
              In your authenticator app (Google Authenticator, Microsoft Authenticator, 1Password
              and others), add an account with this setup key:
            </p>
            <p className="setup-key">
              <code>{setup.key.match(/.{1,4}/g)?.join(' ')}</code>
            </p>
            <p className="muted">
              Or open <a href={setup.uri}>this setup link</a> on the phone that has the app.
            </p>
          </div>
        )}
        {(setup || mfa.data?.enabled) && (
          <form className="inline-actions" onSubmit={submit}>
            <label className="inline-field">
              {mfa.data?.enabled ? 'Code to turn it off' : 'Code from the app'}{' '}
              <input
                inputMode="numeric"
                autoComplete="one-time-code"
                required
                maxLength={32}
                value={code}
                onChange={(event) => setCode(event.target.value)}
              />
            </label>
            <button
              className={mfa.data?.enabled ? 'danger-button' : 'primary-button'}
              disabled={enable.isPending || disable.isPending}
            >
              {mfa.data?.enabled ? 'Turn off' : 'Confirm and turn on'}
            </button>
          </form>
        )}
        {failure && (
          <p className="error" role="alert">
            {failure instanceof ApiError ? failure.message : 'Something went wrong. Try again.'}
          </p>
        )}
      </section>
    </main>
  );
}
