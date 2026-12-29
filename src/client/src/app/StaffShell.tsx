import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { getScanInboxSummary, scanInboxKeys } from '../features/scan-inbox/scan-inbox-api';
import {
  CalendarDays,
  ChevronsLeft,
  ChevronsRight,
  Factory,
  HeartPulse,
  LayoutList,
  LogOut,
  Menu,
  MessageSquare,
  Receipt,
  ScrollText,
  Search,
  Settings,
  UserRound,
  Users,
  X,
  type LucideIcon,
  ScanLine,
} from 'lucide-react';
import { useState } from 'react';
import { NavLink, Outlet, useLocation } from 'react-router';
import { NotificationBell } from './NotificationBell';
import { useDetailsPopovers } from '../lib/use-click-away';
import { CommandBar, openCommandBar } from '../features/workday/CommandBar';
import { getInbox } from '../features/messaging/messaging-api';
import {
  can,
  roleLabels,
  signOut,
  STAFF_SESSION_KEY,
  type StaffSession,
} from '../features/auth/staff-session';

const COLLAPSED_KEY = 'pms.sidebar.collapsed';

function startsCollapsed() {
  const saved = window.localStorage.getItem(COLLAPSED_KEY);
  if (saved !== null) return saved === 'true';
  return window.matchMedia?.('(max-width: 1100px)').matches ?? false;
}

type Item = { to: string; label: string; icon: LucideIcon; badge?: number; show: boolean };

/**
 * The staff workspace: a left sidebar that collapses to icons, and a slim top bar with patient search, notifications
 * and the user menu, so the page below gets the full height.
 */
export function StaffShell({ session }: { session: StaffSession }) {
  const queryClient = useQueryClient();
  const [collapsed, setCollapsed] = useState(startsCollapsed);
  // On a phone or a tablet held upright the menu slides in over the page instead of taking a column.
  // It remembers the page it was opened on, so going anywhere else closes it.
  const location = useLocation();
  const here = location.pathname + location.search;
  const [menuOpenOn, setMenuOpenOn] = useState<string | null>(null);
  const menuOpen = menuOpenOn === here;
  const setMenuOpen = (open: boolean) => setMenuOpenOn(open ? here : null);
  useDetailsPopovers();
  const canSchedule = can(session, 'ManageAppointments');
  const inbox = useQuery({
    queryKey: ['inbox'],
    queryFn: ({ signal }) => getInbox(signal),
    enabled: canSchedule,
    refetchInterval: 60_000,
  });
  const scans = useQuery({
    queryKey: scanInboxKeys.summary,
    queryFn: ({ signal }) => getScanInboxSummary(signal),
    enabled: canSchedule,
    refetchInterval: 60_000,
  });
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

  const items: Item[] = [
    { to: '/today', label: 'Today', icon: LayoutList, show: true },
    { to: '/schedule', label: 'Schedule', icon: CalendarDays, show: canSchedule },
    { to: '/patients', label: 'Patients', icon: Users, show: true },
    {
      to: '/messages',
      label: 'Messages',
      icon: MessageSquare,
      badge: inbox.data?.unreadTotal,
      show: canSchedule,
    },
    {
      to: '/scan-inbox',
      label: 'Scan inbox',
      icon: ScanLine,
      badge: scans.data?.waiting,
      show: canSchedule,
    },
    { to: '/billing', label: 'Billing', icon: Receipt, show: can(session, 'RecordPayments') },
    { to: '/production', label: 'Production', icon: Factory, show: true },
    {
      to: '/audit',
      label: 'Audit log',
      icon: ScrollText,
      show: can(session, 'ViewAudit') && !can(session, 'ManagePractice'),
    },
    { to: '/settings', label: 'Settings', icon: Settings, show: can(session, 'ManagePractice') },
  ];

  function toggle() {
    setCollapsed((value) => {
      window.localStorage.setItem(COLLAPSED_KEY, String(!value));
      return !value;
    });
  }

  const roles = session.roles.map((role) => roleLabels[role]).join(', ');
  return (
    <div className={`app-shell${collapsed ? ' collapsed' : ''}${menuOpen ? ' menu-open' : ''}`}>
      <aside className="app-sidebar" id="app-menu">
        <NavLink to="/today" className="brand-lockup" title="Dental PMS">
          <HeartPulse size={22} aria-hidden="true" />
          <span className="nav-label">Dental PMS</span>
        </NavLink>
        <nav className="primary-nav" aria-label="Primary navigation">
          {items
            .filter((item) => item.show)
            .map(({ to, label, icon: Icon, badge }) => (
              <NavLink key={to} to={to} title={collapsed ? label : undefined}>
                <Icon size={18} aria-hidden="true" />
                <span className="nav-label">{label}</span>
                {!!badge && (
                  <span
                    className="nav-badge"
                    aria-label={label === 'Scan inbox' ? `${badge} waiting` : `${badge} unread`}
                  >
                    {badge}
                  </span>
                )}
              </NavLink>
            ))}
        </nav>
        <button
          className="sidebar-toggle"
          onClick={toggle}
          aria-label={collapsed ? 'Expand menu' : 'Collapse menu'}
          title={collapsed ? 'Expand menu' : 'Collapse menu'}
        >
          {collapsed ? <ChevronsRight size={18} /> : <ChevronsLeft size={18} />}
          <span className="nav-label">Collapse</span>
        </button>
      </aside>
      {menuOpen && (
        <button
          className="menu-backdrop"
          aria-label="Close menu"
          tabIndex={-1}
          onClick={() => setMenuOpen(false)}
        />
      )}
      <div className="app-main">
        <header className="app-topbar">
          <button
            className="menu-button"
            onClick={() => setMenuOpen(!menuOpen)}
            aria-expanded={menuOpen}
            aria-controls="app-menu"
            aria-label={menuOpen ? 'Close menu' : 'Open menu'}
          >
            {menuOpen ? <X size={20} aria-hidden="true" /> : <Menu size={20} aria-hidden="true" />}
          </button>
          <button className="topbar-search" onClick={openCommandBar}>
            <Search size={16} aria-hidden="true" />
            <span>Search patients or pages</span>
            <kbd>⌘K</kbd>
          </button>
          <div className="topbar-actions">
            <NotificationBell />
            <details className="user-menu" data-popover>
              <summary>
                <UserRound size={18} aria-hidden="true" />
                <span className="user-menu-name">{session.name}</span>
              </summary>
              <div className="user-menu-panel">
                <p>
                  <strong>{session.name}</strong>
                  {roles && <span className="muted">{roles}</span>}
                </p>
                <NavLink to="/account">Account and sign-in</NavLink>
                <button
                  className="text-button"
                  onClick={() => logout.mutate()}
                  disabled={logout.isPending}
                >
                  <LogOut size={16} aria-hidden="true" />
                  {logout.isPending ? 'Signing out…' : 'Sign out'}
                </button>
              </div>
            </details>
          </div>
        </header>
        {logout.isError && (
          <p className="workspace-content error" role="alert">
            Unable to sign out. Please try again.
          </p>
        )}
        <CommandBar session={session} />
        <Outlet />
      </div>
    </div>
  );
}
