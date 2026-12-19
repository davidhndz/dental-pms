import { useMutation, useQueryClient } from '@tanstack/react-query';
import { HeartPulse, LogOut } from 'lucide-react';
import { NavLink, Outlet } from 'react-router';
import { NotificationBell } from './NotificationBell';
import { CommandBar } from '../features/workday/CommandBar';
import {
  can,
  roleLabels,
  signOut,
  STAFF_SESSION_KEY,
  type StaffSession,
} from '../features/auth/staff-session';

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
          <NavLink to="/my-day">My day</NavLink>
          {can(session, 'ManageAppointments') && <NavLink to="/schedule">Schedule</NavLink>}
          {can(session, 'ManageAppointments') && <NavLink to="/treatments">Treatments</NavLink>}
          {can(session, 'ManageAppointments') && <NavLink to="/messages">Messages</NavLink>}
          {can(session, 'ManageAppointments') && <NavLink to="/recall">Recall</NavLink>}
          {can(session, 'RecordPayments') && <NavLink to="/claims">Claims</NavLink>}
          <NavLink to="/production">Production</NavLink>
          {can(session, 'ViewAudit') && <NavLink to="/audit">Audit log</NavLink>}
          {can(session, 'ManagePractice') && <NavLink to="/settings">Settings</NavLink>}
        </nav>
        <div className="session-controls">
          <NotificationBell />
          <div className="staff-context">
            <NavLink to="/account" className="staff-name">
              <strong>{session.name}</strong>
            </NavLink>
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
      <CommandBar session={session} />
      <Outlet />
    </>
  );
}
