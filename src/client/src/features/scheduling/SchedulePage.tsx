import FullCalendar from '@fullcalendar/react';
import interactionPlugin from '@fullcalendar/interaction';
import luxonPlugin from '@fullcalendar/luxon3';
import timeGridPlugin from '@fullcalendar/timegrid';
import { useQuery } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { CalendarPlus, ChevronLeft, ChevronRight } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router';
import { AppointmentEditor, type AppointmentEditorInput } from './AppointmentEditor';
import { VisitDetails } from './VisitDetails';
import {
  getAppointments,
  getScheduleOptions,
  type Appointment,
  type ScheduleOptions,
} from './schedule-api';
import { dateTimeInput, displayTime, statusLabel } from './schedule-time';

export function SchedulePage() {
  const settings = useQuery({
    queryKey: ['schedule-options'],
    queryFn: ({ signal }) => getScheduleOptions(signal),
  });
  if (settings.isPending)
    return (
      <main className="workspace-content" role="status">
        Loading schedule…
      </main>
    );
  if (settings.isError)
    return (
      <main className="workspace-content">
        <p role="alert" className="error">
          Unable to load scheduling configuration.
        </p>
        <button className="secondary-button" onClick={() => void settings.refetch()}>
          Try again
        </button>
      </main>
    );
  return <ScheduleWorkspace options={settings.data} />;
}

function ScheduleWorkspace({ options }: { options: ScheduleOptions }) {
  const [params, setParams] = useSearchParams();
  const date = params.get('date') || options.today;
  const zone = options.timezone;
  const parsed = DateTime.fromISO(date, { zone });
  const day = parsed.isValid
    ? parsed.startOf('day')
    : DateTime.fromISO(options.today, { zone }).startOf('day');
  const currentDate = day.toISODate() ?? options.today;
  const incomingPatient = params.get('patient') || undefined;
  const treatmentId = params.get('treatment') || undefined;
  const duration = Number(params.get('minutes'));
  const [providerId, setProvider] = useState('');
  const [operatoryId, setOperatory] = useState('');
  const [editor, setEditor] = useState<AppointmentEditorInput | null>(
    incomingPatient
      ? {
          patientId: incomingPatient,
          start: `${currentDate}T09:00`,
          treatmentId,
          treatmentMinutes:
            Number.isInteger(duration) && duration >= 1 && duration <= 1440 ? duration : undefined,
        }
      : null,
  );
  const [selectedId, setSelected] = useState<string | null>(() => params.get('visit'));
  const [message, setMessage] = useState('');
  const range = {
    from: day.toISO() ?? '',
    to: day.plus({ days: 1 }).toISO() ?? '',
    providerId,
    operatoryId,
    includeOpenVisits: currentDate === options.today,
  };
  const appointments = useQuery({
    queryKey: ['appointments', range],
    queryFn: ({ signal }) => getAppointments(range, signal),
    refetchInterval: 30_000,
  });
  const items = appointments.data ?? [];
  const selected = items.find((item) => item.id === selectedId);
  const visible = items.filter((item) => item.status !== 'Cancelled' && item.status !== 'NoShow');

  function pickDate(next: string) {
    setParams({ date: next });
    setSelected(null);
  }

  function newAppointment(instant?: string) {
    setMessage('');
    setSelected(null);
    setEditor({
      start: instant ? dateTimeInput(instant, zone) : `${currentDate}T09:00`,
      slotInstant: instant,
      providerId,
      operatoryId,
    });
  }

  function onSaved(item: Appointment) {
    const moving = !!editor?.previous;
    const date = DateTime.fromISO(item.scheduledStart, { zone }).toISODate() ?? options.today;
    setEditor(null);
    setParams({ date });
    if (providerId && item.providerId !== providerId) setProvider('');
    if (operatoryId && item.operatoryId !== operatoryId) setOperatory('');
    setSelected(item.id);
    setMessage(moving ? 'Appointment rescheduled.' : 'Appointment booked.');
  }

  return (
    <main className="workspace-content schedule-workspace">
      <div className="page-heading">
        <div>
          <h1>Schedule</h1>
          <p className="muted">
            {day.toLocaleString(DateTime.DATE_HUGE)} · {zone}
          </p>
        </div>
        <button className="primary-button" onClick={() => newAppointment()}>
          <CalendarPlus size={18} aria-hidden="true" /> Book appointment
        </button>
      </div>
      {message && (
        <p className="settings-feedback" role="status">
          {message}
        </p>
      )}
      {editor && (
        <AppointmentEditor
          input={editor}
          options={options}
          close={() => setEditor(null)}
          saved={onSaved}
        />
      )}
      {selected && !editor && (
        <VisitDetails
          key={selected.id}
          item={selected}
          options={options}
          close={() => setSelected(null)}
          edit={() =>
            setEditor({ previous: selected, start: dateTimeInput(selected.scheduledStart, zone) })
          }
        />
      )}
      <div className="schedule-toolbar surface">
        <div className="inline-actions">
          <button
            className="secondary-button"
            aria-label="Previous day"
            onClick={() => pickDate(day.minus({ days: 1 }).toISODate() ?? currentDate)}
          >
            <ChevronLeft size={17} aria-hidden="true" />
          </button>
          <button className="secondary-button" onClick={() => pickDate(options.today)}>
            Today
          </button>
          <button
            className="secondary-button"
            aria-label="Next day"
            onClick={() => pickDate(day.plus({ days: 1 }).toISODate() ?? currentDate)}
          >
            <ChevronRight size={17} aria-hidden="true" />
          </button>
          <label className="schedule-date">
            Date
            <input
              type="date"
              value={currentDate}
              onChange={(event) => {
                if (event.target.value) pickDate(event.target.value);
              }}
            />
          </label>
        </div>
        <div className="inline-actions">
          <label className="schedule-filter">
            Provider
            <select value={providerId} onChange={(event) => setProvider(event.target.value)}>
              <option value="">All providers</option>
              {options.providers.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.name}
                </option>
              ))}
            </select>
          </label>
          <label className="schedule-filter">
            Operatory
            <select value={operatoryId} onChange={(event) => setOperatory(event.target.value)}>
              <option value="">All operatories</option>
              {options.operatories.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.name}
                </option>
              ))}
            </select>
          </label>
        </div>
      </div>
      {appointments.isPending && <p role="status">Loading appointments…</p>}
      {appointments.isError && (
        <p className="error" role="alert">
          Unable to load appointments.{' '}
          <button className="text-button" onClick={() => void appointments.refetch()}>
            Try again
          </button>
        </p>
      )}
      <div className="schedule-grid">
        <section className="surface schedule-calendar" aria-label="Daily calendar">
          <FullCalendar
            key={currentDate}
            plugins={[timeGridPlugin, interactionPlugin, luxonPlugin]}
            timeZone={zone}
            initialDate={currentDate}
            initialView="timeGridDay"
            headerToolbar={false}
            allDaySlot={false}
            height={620}
            scrollTime="08:00:00"
            nowIndicator
            dateClick={(info) => newAppointment(info.date.toISOString())}
            eventClick={(info) => {
              setEditor(null);
              setSelected(info.event.id);
            }}
            events={visible.map((item) => ({
              id: item.id,
              title: `${item.patientName} · ${item.appointmentTypeName}`,
              start: item.scheduledStart,
              end: item.scheduledEnd,
              classNames: [`visit-${item.status}`],
            }))}
            eventContent={(event) => {
              const status = items.find((item) => item.id === event.event.id)?.status;
              return (
                <>
                  <span className="schedule-event-time">{event.timeText}</span>
                  <strong>{event.event.title}</strong>
                  {status && <span>{statusLabel[status]}</span>}
                </>
              );
            }}
          />
        </section>
        <section className="surface form-surface" aria-label="Appointment and patient flow list">
          <h2>{currentDate === options.today ? 'Today’s patient flow' : 'Appointments'}</h2>
          {!appointments.isPending && !appointments.isError && (
            <VisitList
              items={items}
              timezone={zone}
              select={(id) => {
                setEditor(null);
                setSelected(id);
              }}
            />
          )}
        </section>
      </div>
    </main>
  );
}

function VisitList({
  items,
  timezone,
  select,
}: {
  items: Appointment[];
  timezone: string;
  select: (id: string) => void;
}) {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const interval = window.setInterval(() => setNow(Date.now()), 30_000);
    return () => window.clearInterval(interval);
  }, []);
  if (!items.length) return <p className="muted">No appointments for this view.</p>;

  const groups = [
    { label: 'Waiting', show: (item: Appointment) => item.status === 'CheckedIn' },
    { label: 'In treatment', show: (item: Appointment) => item.status === 'InTreatment' },
    {
      label: 'Other appointments',
      show: (item: Appointment) => item.status !== 'CheckedIn' && item.status !== 'InTreatment',
    },
  ];
  return groups.map(({ label, show }) => {
    const group = items.filter(show);
    return (
      <div className="visit-list-group" key={label}>
        <h3>{label}</h3>
        {!group.length ? (
          <p className="muted">None</p>
        ) : (
          <ul className="record-list">
            {group.map((item) => {
              const overrun =
                (item.actualEnd
                  ? Date.parse(item.actualEnd)
                  : item.status === 'InTreatment'
                    ? now
                    : 0) > Date.parse(item.scheduledEnd);
              return (
                <li key={item.id}>
                  <button className="text-button" onClick={() => select(item.id)}>
                    {item.patientName}
                  </button>
                  <span className="record-reference">
                    {displayTime(item.scheduledStart, timezone)} · {item.providerName} ·{' '}
                    {item.operatoryName}
                  </span>
                  <span className="record-reference">
                    {statusLabel[item.status]}
                    {overrun ? ' · Visit overrun' : ''}
                  </span>
                </li>
              );
            })}
          </ul>
        )}
      </div>
    );
  });
}
