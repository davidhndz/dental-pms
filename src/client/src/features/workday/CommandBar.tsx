import { useQuery } from '@tanstack/react-query';
import { useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate } from 'react-router';
import { can, type Permission, type StaffSession } from '../auth/staff-session';
import { searchPatients } from '../patients/patient-api';

type Command = { label: string; hint: string; to: string };

const pages: (Command & { permission?: Permission })[] = [
  { label: 'My day', hint: 'Page', to: '/my-day' },
  { label: 'Patients', hint: 'Page', to: '/patients' },
  { label: 'New patient', hint: 'Action', to: '/patients/new' },
  { label: 'Schedule', hint: 'Page', to: '/schedule', permission: 'ManageAppointments' },
  { label: 'Treatments', hint: 'Page', to: '/treatments', permission: 'ManageAppointments' },
  { label: 'Messages', hint: 'Page', to: '/messages', permission: 'ManageAppointments' },
  { label: 'Recall list', hint: 'Page', to: '/recall', permission: 'ManageAppointments' },
  { label: 'Claims', hint: 'Page', to: '/claims', permission: 'RecordPayments' },
  { label: 'Production', hint: 'Page', to: '/production' },
  { label: 'Audit log', hint: 'Page', to: '/audit', permission: 'ViewAudit' },
  { label: 'Settings', hint: 'Page', to: '/settings', permission: 'ManagePractice' },
  { label: 'Your account', hint: 'Page', to: '/account' },
];

/** ⌘K / Ctrl+K: type part of a patient's name, number or a page, then Enter. */
export function CommandBar({ session }: { session: StaffSession }) {
  const [open, setOpen] = useState(false);
  const [text, setText] = useState('');
  const [active, setActive] = useState(0);
  const input = useRef<HTMLInputElement>(null);
  const navigate = useNavigate();

  useEffect(() => {
    function onKey(event: KeyboardEvent) {
      if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault();
        setOpen((value) => !value);
        setText('');
        setActive(0);
      } else if (event.key === 'Escape') setOpen(false);
    }
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);

  const term = text.trim();
  const patients = useQuery({
    queryKey: ['command-patients', term],
    queryFn: ({ signal }) => searchPatients(term, false, 1, signal),
    enabled: open && term.length >= 2,
    staleTime: 30_000,
  });
  const results = useMemo<Command[]>(() => {
    const lower = term.toLowerCase();
    const matches = pages
      .filter((page) => !page.permission || can(session, page.permission))
      .filter((page) => !lower || page.label.toLowerCase().includes(lower));
    const people = (patients.data?.items ?? []).slice(0, 6).map((patient) => ({
      label: `${patient.firstName} ${patient.lastName}`,
      hint: `Patient ${patient.patientNumber}`,
      to: `/patients/${patient.id}`,
    }));
    return [...people, ...matches].slice(0, 10);
  }, [term, patients.data, session]);

  if (!open) return null;
  const go = (command: Command | undefined) => {
    if (!command) return;
    setOpen(false);
    void navigate(command.to);
  };
  return (
    <div className="command-backdrop" onMouseDown={() => setOpen(false)}>
      <div
        className="command-bar"
        role="dialog"
        aria-modal="true"
        aria-label="Find a patient or page"
        onMouseDown={(event) => event.stopPropagation()}
      >
        <input
          ref={input}
          autoFocus
          value={text}
          placeholder="Find a patient, or go to a page…"
          aria-label="Find a patient or page"
          aria-controls="command-results"
          onChange={(event) => {
            setText(event.target.value);
            setActive(0);
          }}
          onKeyDown={(event) => {
            if (event.key === 'ArrowDown') {
              event.preventDefault();
              setActive((value) => Math.min(value + 1, results.length - 1));
            } else if (event.key === 'ArrowUp') {
              event.preventDefault();
              setActive((value) => Math.max(value - 1, 0));
            } else if (event.key === 'Enter') go(results[active]);
          }}
        />
        <ul id="command-results" role="listbox">
          {results.map((command, index) => (
            <li
              key={command.to}
              role="option"
              aria-selected={index === active}
              className={index === active ? 'active' : ''}
              onMouseEnter={() => setActive(index)}
              onClick={() => go(command)}
            >
              <span>{command.label}</span>
              <small>{command.hint}</small>
            </li>
          ))}
          {term.length >= 2 && patients.isFetching && (
            <li className="muted">Searching patients…</li>
          )}
          {results.length === 0 && !patients.isFetching && <li className="muted">No matches</li>}
        </ul>
      </div>
    </div>
  );
}
