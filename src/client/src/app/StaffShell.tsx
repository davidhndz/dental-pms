import { useMutation, useQueryClient } from '@tanstack/react-query';
import { HeartPulse, LogOut } from 'lucide-react';
import { NavLink, Outlet } from 'react-router';
import { NotificationBell } from './NotificationBell';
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
        <NavLink to="/patients" className="brand-lockup">
          <HeartPulse size={22} aria-hidden="true" /> Dental PMS
        </NavLink>
        <nav className="primary-nav" aria-label="Primary navigation">
          <NavLink to="/dashboard">Dashboard</NavLink>
          <NavLink to="/patients">Patients</NavLink>
          <NavLink to="/schedule">Schedule</NavLink>
          <NavLink to="/treatments">Treatments</NavLink>
          <NavLink to="/recall">Recall</NavLink>
          <NavLink to="/production">Production</NavLink>
          {session.roles.includes('Administrator') && <NavLink to="/settings">Settings</NavLink>}
        </nav>
        <div className="session-controls">
          <NotificationBell />
          <div className="staff-context">
            <strong>{session.name}</strong>
            {session.roles.length > 0 && (
              <span>{session.roles.map((role) => roleLabels[role]).join(', ')}</span>
            )}
          </div>
          <button
            className="secondary-button"
            onClick={() => logout.mutate()}
            disabled={logout.isPending}
          >
            <LogOut size={16} aria-hidden="true" />
            {logout.isPending ? 'Signing out…' : 'Sign out'}
          </button>
        </div>
      </header>
      {logout.isError && (
        <p className="workspace-content error" role="alert">
          Unable to sign out. Please try again.
        </p>
      )}
      <Outlet />
    </>
  );
}
