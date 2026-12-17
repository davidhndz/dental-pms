import type { EventDropArg } from '@fullcalendar/core';
import FullCalendar from '@fullcalendar/react';
import interactionPlugin, { type EventResizeDoneArg } from '@fullcalendar/interaction';
import luxonPlugin from '@fullcalendar/luxon3';
import timeGridPlugin from '@fullcalendar/timegrid';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { CalendarPlus, ChevronLeft, ChevronRight } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router';
import { ApiError } from '../../lib/http';
import { invalidateTreatment } from '../treatments/treatment-api';
import { AppointmentEditor, type AppointmentEditorInput } from './AppointmentEditor';
import { VisitDetails } from './VisitDetails';
import {
  getAppointments,
  getScheduleOptions,
  saveAppointment,
  type Appointment,
  type ScheduleOptions,
} from './schedule-api';
import {
  axisRange,
  clock,
  closedIntervals,
  intersect,
  MAX_COLUMNS,
  openIntervals,
  providerColor,
  readVirtualStart,
  SLOT_MINUTES,
  toMinutes,
  virtualDay,
  virtualMinutes,
  virtualStart,
} from './schedule-columns';
import { dateTimeInput, displayTime, resolveStart, statusLabel } from './schedule-time';

type ColumnMode = 'provider' | 'operatory';
type Notice = { kind: 'info' | 'error'; text: string };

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
  const queryClient = useQueryClient();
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
  const [mode, setMode] = useState<ColumnMode>('provider');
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
  const [notice, setNotice] = useState<Notice | null>(null);
  const [now, setNow] = useState(() => DateTime.now().setZone(zone));
  useEffect(() => {
    const interval = window.setInterval(() => setNow(DateTime.now().setZone(zone)), 60_000);
    return () => window.clearInterval(interval);
  }, [zone]);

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

  const allColumns =
    mode === 'provider'
      ? options.providers.filter((item) => !providerId || item.id === providerId)
      : options.operatories.filter((item) => !operatoryId || item.id === operatoryId);
  const columns = allColumns.slice(0, MAX_COLUMNS);
  const providerIndex = (id: string) => options.providers.findIndex((item) => item.id === id);
  const columnOf = (item: Appointment) =>
    columns.findIndex(
      (column) => column.id === (mode === 'provider' ? item.providerId : item.operatoryId),
    );

  const calendarEvents = (() => {
    const practiceOpen = openIntervals(options.practiceHours, day);
    const spans = visible.map((item) => ({
      start: toMinutes(dateTimeInput(item.scheduledStart, zone).slice(11)),
      end: toMinutes(dateTimeInput(item.scheduledEnd, zone).slice(11)) || 24 * 60,
    }));
    const axis = axisRange(practiceOpen, spans);
    const shading = columns.flatMap((column, index) => {
      const provider = options.providers.find((item) => item.id === column.id);
      const open =
        mode === 'provider' && provider
          ? intersect(practiceOpen, openIntervals(provider.hours, day))
          : practiceOpen;
      return closedIntervals(open, axis.start, axis.end).map((gap) => ({
        start: `${virtualDay(index)}T${clock(gap.start)}`,
        end: `${virtualDay(index)}T${clock(gap.end)}`,
        display: 'background' as const,
        classNames: ['closed-time'],
      }));
    });
    const marker =
      currentDate === options.today && now.hour * 60 >= axis.start && now.hour * 60 < axis.end
        ? columns.map((_, index) => ({
            start: `${virtualDay(index)}T${now.toFormat('HH:mm:ss')}`,
            end: `${virtualDay(index)}T${now.plus({ minutes: 1 }).toFormat('HH:mm:ss')}`,
            display: 'background' as const,
            classNames: ['now-line'],
          }))
        : [];
    const appointmentEvents = visible.flatMap((item) => {
      const index = columnOf(item);
      if (index < 0) return [];
      const color = providerColor(providerIndex(item.providerId));
      return [
        {
          id: item.id,
          title: `${item.patientName} · ${item.appointmentTypeName}`,
          start: virtualStart(item.scheduledStart, index, zone),
          end: virtualStart(item.scheduledEnd, index, zone),
          editable: item.status === 'Scheduled',
          backgroundColor: color.background,
          borderColor: color.border,
          textColor: '#1a3d31',
          classNames: [`visit-${item.status}`],
        },
      ];
    });
    return { axis, events: [...shading, ...marker, ...appointmentEvents] };
  })();

  function pickDate(next: string) {
    setParams({ date: next });
    setSelected(null);
  }

  function newAppointment(slot?: { column: number; time: string }) {
    setNotice(null);
    setSelected(null);
    const column = slot ? columns[slot.column] : undefined;
    const start = `${currentDate}T${slot?.time ?? '09:00'}`;
    setEditor({
      start,
      slotInstant: slot ? (resolveStart(start, zone) ?? undefined) : undefined,
      providerId: mode === 'provider' ? (column?.id ?? providerId) : providerId,
      operatoryId: mode === 'operatory' ? (column?.id ?? operatoryId) : operatoryId,
    });
  }

  function onSaved(item: Appointment) {
    const moving = !!editor?.previous;
    const savedDate = DateTime.fromISO(item.scheduledStart, { zone }).toISODate() ?? options.today;
    setEditor(null);
    setParams({ date: savedDate });
    if (providerId && item.providerId !== providerId) setProvider('');
    if (operatoryId && item.operatoryId !== operatoryId) setOperatory('');
    setSelected(item.id);
    setNotice({ kind: 'info', text: moving ? 'Appointment rescheduled.' : 'Appointment booked.' });
  }

  const move = useMutation({
    mutationFn: (input: { item: Appointment; values: Parameters<typeof saveAppointment>[0] }) =>
      saveAppointment(input.values, input.item),
  });

  async function reschedule(info: EventDropArg | EventResizeDoneArg) {
    const item = items.find((entry) => entry.id === info.event.id);
    const { columnIndex, time } = readVirtualStart(info.event.startStr);
    const column = columns[columnIndex];
    const scheduledStart = resolveStart(`${currentDate}T${time}`, zone);
    if (!item || !column || !scheduledStart) {
      info.revert();
      setNotice({ kind: 'error', text: 'That time cannot be booked. Choose an unambiguous slot.' });
      return;
    }

    try {
      const saved = await move.mutateAsync({
        item,
        values: {
          patientId: item.patientId,
          providerId: mode === 'provider' ? column.id : item.providerId,
          operatoryId: mode === 'operatory' ? column.id : item.operatoryId,
          appointmentTypeId: item.appointmentTypeId,
          scheduledStart,
          durationMinutes: virtualMinutes(info.event.startStr, info.event.endStr),
          treatmentItemIds: item.treatments.filter((link) => link.active).map((link) => link.id),
        },
      });
      await invalidateTreatment(queryClient, saved.patientId);
      setNotice({
        kind: 'info',
        text: `${saved.patientName} moved to ${displayTime(saved.scheduledStart, zone)}.`,
      });
    } catch (error) {
      info.revert();
      setNotice({
        kind: 'error',
        text: error instanceof ApiError ? error.message : 'Unable to move the appointment.',
      });
    }
  }

  return (
    <main
      className={`workspace-content schedule-workspace${editor || selected ? ' has-drawer' : ''}`}
    >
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
      {notice && (
        <p
          className={notice.kind === 'error' ? 'error' : 'settings-feedback'}
          role={notice.kind === 'error' ? 'alert' : 'status'}
        >
          {notice.text}
        </p>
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
          <div className="segmented" role="group" aria-label="Calendar columns">
            {(['provider', 'operatory'] as const).map((value) => (
              <button
                key={value}
                type="button"
                aria-pressed={mode === value}
                onClick={() => setMode(value)}
              >
                By {value}
              </button>
            ))}
          </div>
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
      <ul className="schedule-legend" aria-label="Provider colors">
        {options.providers.map((item, index) => (
          <li key={item.id}>
            <span
              className="legend-swatch"
              style={{
                background: providerColor(index).background,
                borderColor: providerColor(index).border,
              }}
            />
            {item.name}
          </li>
        ))}
        <li>
          <span className="legend-swatch closed-swatch" /> Closed or unavailable
        </li>
      </ul>
      {allColumns.length > MAX_COLUMNS && (
        <p className="muted">Showing the first {MAX_COLUMNS} columns. Use a filter to narrow.</p>
      )}
      {appointments.isPending && <p role="status">Loading appointments…</p>}
      {appointments.isError && (
        <p className="error" role="alert">
          Unable to load appointments.{' '}
          <button className="text-button" onClick={() => void appointments.refetch()}>
            Try again
          </button>
        </p>
      )}
      <section className="surface schedule-calendar" aria-label="Daily calendar">
        {columns.length === 0 ? (
          <p className="muted">No active {mode}s to show.</p>
        ) : (
          <FullCalendar
            key={`${mode}-${columns.map((item) => item.id).join()}`}
            plugins={[timeGridPlugin, interactionPlugin, luxonPlugin]}
            timeZone={zone}
            initialDate="2001-01-01"
            initialView="columns"
            views={{ columns: { type: 'timeGrid', duration: { days: columns.length } } }}
            headerToolbar={false}
            allDaySlot={false}
            height="auto"
            slotMinTime={clock(calendarEvents.axis.start)}
            slotMaxTime={clock(calendarEvents.axis.end)}
            slotDuration={clock(SLOT_MINUTES)}
            slotLabelInterval="01:00:00"
            editable
            eventOverlap
            dayHeaderContent={(arg) => columns[(arg.dow + 6) % 7]?.name ?? ''}
            dayHeaderDidMount={(arg) => {
              // FullCalendar labels the cell with its virtual weekday; name the column instead.
              const name = columns[(arg.dow + 6) % 7]?.name;
              if (name) arg.el.querySelector('a')?.setAttribute('aria-label', name);
            }}
            dateClick={(info) => {
              const { columnIndex, time } = readVirtualStart(info.dateStr);
              newAppointment({ column: columnIndex, time });
            }}
            eventClick={(info) => {
              setEditor(null);
              setSelected(info.event.id);
            }}
            eventDrop={(info) => void reschedule(info)}
            eventResize={(info) => void reschedule(info)}
            events={calendarEvents.events}
            eventContent={(event) => {
              const item = items.find((entry) => entry.id === event.event.id);
              if (!item) return null;
              return (
                <>
                  <span className="schedule-event-time">{event.timeText}</span>
                  <strong>{item.patientName}</strong>
                  <span>
                    {item.appointmentTypeName}
                    {item.treatments.some((link) => link.active) ? ' · Tx' : ''}
                  </span>
                  {item.status !== 'Scheduled' && <span>{statusLabel[item.status]}</span>}
                </>
              );
            }}
          />
        )}
      </section>
      {(editor || selected) && (
        <aside className="schedule-drawer" aria-label="Appointment panel">
          {editor ? (
            <AppointmentEditor
              key={
                editor.previous?.id ?? `${editor.start}-${editor.providerId}-${editor.operatoryId}`
              }
              input={editor}
              options={options}
              close={() => setEditor(null)}
              saved={onSaved}
            />
          ) : (
            selected && (
              <VisitDetails
                key={selected.id}
                item={selected}
                options={options}
                close={() => setSelected(null)}
                edit={() =>
                  setEditor({
                    previous: selected,
                    start: dateTimeInput(selected.scheduledStart, zone),
                  })
                }
              />
            )
          )}
        </aside>
      )}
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
  return (
    <div className="visit-list-groups">
      {groups.map(({ label, show }) => {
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
      })}
    </div>
  );
}
