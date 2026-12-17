import { useMutation, useQueryClient } from '@tanstack/react-query';
import { HeartPulse, LogOut } from 'lucide-react';
import { signOut, STAFF_SESSION_KEY, type StaffSession } from '../features/auth/staff-session';

const roleLabels = {
  Administrator: 'Administrator',
  FrontDesk: 'Front desk',
  ClinicalProvider: 'Clinical provider',
};

export function StaffShell({ session }: { session: StaffSession }) {
  const queryClient = useQueryClient();
  const logout = useMutation({
    mutationFn: signOut,
    onSuccess: async () => {
      await queryClient.cancelQueries();
      queryClient.removeQueries({
        predicate: (query) => query.queryKey[0] !== STAFF_SESSION_KEY[0],
      });
      queryClient.setQueryData(STAFF_SESSION_KEY, null);
      queryClient.getMutationCache().clear();
    },
  });

  return (
    <>
      <header className="workspace-header">
        <div className="brand-lockup">
          <HeartPulse size={22} aria-hidden="true" /> Dental PMS
        </div>
        <button
          className="secondary-button"
          onClick={() => logout.mutate()}
          disabled={logout.isPending}
        >
          <LogOut size={16} aria-hidden="true" />
          {logout.isPending ? 'Signing out…' : 'Sign out'}
        </button>
      </header>
      <main className="workspace-content">
        <h1>{session.name}</h1>
        {session.roles.length > 0 && (
          <p className="muted">{session.roles.map((role) => roleLabels[role]).join(', ')}</p>
        )}
        {logout.isError && (
          <p className="error" role="alert">
            Unable to sign out. Please try again.
          </p>
        )}
      </main>
    </>
  );
}
