import { useQuery } from '@tanstack/react-query';
import { Navigate, Route, Routes } from 'react-router';
import { LoginPage } from '../features/auth/LoginPage';
import { loadSession, STAFF_SESSION_KEY } from '../features/auth/staff-session';
import { StaffShell } from './StaffShell';

export function App() {
  const session = useQuery({
    queryKey: STAFF_SESSION_KEY,
    queryFn: ({ signal }) => loadSession(signal),
    retry: false,
  });

  if (session.isPending)
    return (
      <main className="workspace-content" role="status">
        Checking staff session…
      </main>
    );
  if (session.isError) {
    return (
      <main className="workspace-content">
        <p className="error" role="alert">
          Unable to check your session.
        </p>
        <button className="secondary-button" onClick={() => void session.refetch()}>
          Try again
        </button>
      </main>
    );
  }

  return (
    <Routes>
      <Route path="/login" element={session.data ? <Navigate to="/" replace /> : <LoginPage />} />
      <Route
        path="/"
        element={
          session.data ? <StaffShell session={session.data} /> : <Navigate to="/login" replace />
        }
      />
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}
