import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowRight, HeartPulse } from 'lucide-react';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { ApiError } from '../../lib/http';
import { loginSchema, signIn, STAFF_SESSION_KEY, type Credentials } from './staff-session';

export function LoginPage() {
  const queryClient = useQueryClient();
  const [needsCode, setNeedsCode] = useState(false);
  const login = useMutation({
    mutationFn: signIn,
    onError: (error) => {
      if (error instanceof ApiError && error.code === 'MFA_REQUIRED') setNeedsCode(true);
    },
    gcTime: 0,
    onSuccess: async (session) => {
      await queryClient.cancelQueries({ queryKey: STAFF_SESSION_KEY });
      queryClient.setQueryData(STAFF_SESSION_KEY, session);
    },
  });
  const {
    register,
    handleSubmit,
    formState: { errors },
  } = useForm<Credentials>({ resolver: zodResolver(loginSchema) });

  return (
    <main className="login-layout">
      <section className="login-brand" aria-label="Dental PMS">
        <div className="brand-lockup">
          <HeartPulse aria-hidden="true" size={24} />
          <span>Dental PMS</span>
        </div>
      </section>
      <section className="login-panel" aria-labelledby="login-heading">
        <div className="login-content">
          <h1 id="login-heading">Staff sign in</h1>
          <p className="muted">Use your practice account to continue.</p>
          <form onSubmit={handleSubmit((credentials) => login.mutate(credentials))} noValidate>
            <div className="field">
              <label htmlFor="username">Username</label>
              <input
                id="username"
                autoComplete="username"
                aria-invalid={!!errors.username}
                aria-describedby={errors.username ? 'username-error' : undefined}
                {...register('username')}
              />
              {errors.username && (
                <span id="username-error" className="error">
                  {errors.username.message}
                </span>
              )}
            </div>
            <div className="field">
              <label htmlFor="password">Password</label>
              <input
                id="password"
                type="password"
                autoComplete="current-password"
                aria-invalid={!!errors.password}
                aria-describedby={errors.password ? 'password-error' : undefined}
                {...register('password')}
              />
              {errors.password && (
                <span id="password-error" className="error">
                  {errors.password.message}
                </span>
              )}
            </div>
            {needsCode && (
              <div className="field">
                <label htmlFor="code">Authenticator code</label>
                <input
                  id="code"
                  inputMode="numeric"
                  autoComplete="one-time-code"
                  autoFocus
                  placeholder="6-digit code or a recovery code"
                  {...register('code')}
                />
              </div>
            )}
            {login.isError &&
              !(login.error instanceof ApiError && login.error.code === 'MFA_REQUIRED') && (
                <p className="error" role="alert">
                  {login.error instanceof ApiError && login.error.code === 'MFA_INVALID'
                    ? 'That code was not accepted. Try the current code from your app.'
                    : login.error instanceof ApiError && login.error.code === 'LOCKED_OUT'
                      ? 'Too many tries. Wait 15 minutes, then try again.'
                      : login.error instanceof ApiError && login.error.status === 401
                        ? 'The username or password was not accepted.'
                        : 'Unable to sign in. Please try again.'}
                </p>
              )}
            <button className="primary-button" type="submit" disabled={login.isPending}>
              {login.isPending ? 'Signing in…' : 'Sign in'}
              <ArrowRight size={17} aria-hidden="true" />
            </button>
          </form>
        </div>
      </section>
    </main>
  );
}
