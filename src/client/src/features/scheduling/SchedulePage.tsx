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
import {
  AppointmentEditor,
  type AppointmentEditorInput,
  type DraftAppointment,
  type SlotRequest,
} from './AppointmentEditor';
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
import {
  dateTimeInput,
  displayAppointmentDate,
  displayTime,
  resolveStart,
  statusLabel,
} from './schedule-time';
import { weekdays } from '../practice/practice-api';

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

const DRAFT_ID = 'draft-appointment';
type Column = { id: string; name: string; date: DateTime };
type Slot = { date: string; time: string; resourceId: string };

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
  const view: 'day' | 'week' = params.get('view') === 'week' ? 'week' : 'day';
  const weekStart = day.startOf('week');
  const rangeStart = view === 'week' ? weekStart : day;
  const rangeEnd = rangeStart.plus({ days: view === 'week' ? 7 : 1 });
  const incomingPatient = params.get('patient') || undefined;
  const treatmentId = params.get('treatment') || undefined;
  const incomingType = options.appointmentTypes.find((item) => item.id === params.get('type'));
  const duration = Number(params.get('minutes')) || incomingType?.defaultDurationMinutes || 0;
  const [mode, setMode] = useState<ColumnMode>('provider');
  const [providerId, setProvider] = useState('');
  const [operatoryId, setOperatory] = useState('');
  const [editor, setEditor] = useState<AppointmentEditorInput | null>(
    incomingPatient
      ? {
          patientId: incomingPatient,
          start: `${currentDate}T09:00`,
          treatmentId,
          appointmentTypeId: incomingType?.id,
          treatmentMinutes:
            Number.isInteger(duration) && duration >= 1 && duration <= 1440 ? duration : undefined,
        }
      : null,
  );
  const [draft, setDraft] = useState<DraftAppointment | null>(null);
  const [slotRequest, setSlotRequest] = useState<SlotRequest>();
  const [selectedId, setSelected] = useState<string | null>(() => params.get('visit'));
  const [notice, setNotice] = useState<Notice | null>(null);
  const [now, setNow] = useState(() => DateTime.now().setZone(zone));
  useEffect(() => {
    const interval = window.setInterval(() => setNow(DateTime.now().setZone(zone)), 60_000);
    return () => window.clearInterval(interval);
  }, [zone]);

  // The week view follows one provider or operatory, so an empty filter falls back to the first.
  const weekResourceId =
    mode === 'provider'
      ? providerId || options.providers[0]?.id || ''
      : operatoryId || options.operatories[0]?.id || '';
  const weekResourceName = (mode === 'provider' ? options.providers : options.operatories).find(
    (item) => item.id === weekResourceId,
  )?.name;
  const range = {
    from: rangeStart.toISO() ?? '',
    to: rangeEnd.toISO() ?? '',
    providerId: view === 'week' && mode === 'provider' ? weekResourceId : providerId,
    operatoryId: view === 'week' && mode === 'operatory' ? weekResourceId : operatoryId,
    includeOpenVisits:
      options.today >= rangeStart.toISODate()! && options.today < rangeEnd.toISODate()!,
  };
  const appointments = useQuery({
    queryKey: ['appointments', range],
    queryFn: ({ signal }) => getAppointments(range, signal),
    refetchInterval: 30_000,
  });
  const items = appointments.data ?? [];
  const selected = items.find((item) => item.id === selectedId);
  const visible = items.filter((item) => item.status !== 'Cancelled' && item.status !== 'NoShow');

  const localDate = (instant: string) => DateTime.fromISO(instant, { zone }).toISODate() ?? '';
  const practiceOpenDays = new Set(options.practiceHours.map((item) => item.dayOfWeek));
  const weekDates = Array.from({ length: 7 }, (_, index) => weekStart.plus({ days: index })).filter(
    (item) =>
      practiceOpenDays.size === 0 ||
      practiceOpenDays.has(weekdays[item.weekday - 1]!) ||
      visible.some((entry) => localDate(entry.scheduledStart) === item.toISODate()),
  );
  const resourceColumns = (
    mode === 'provider'
      ? options.providers.filter((item) => !providerId || item.id === providerId)
      : options.operatories.filter((item) => !operatoryId || item.id === operatoryId)
  ).slice(0, MAX_COLUMNS);
  const columns: Column[] =
    view === 'week'
      ? weekDates.map((item) => ({
          id: item.toISODate() ?? '',
          name: item.toFormat('ccc d'),
          date: item,
        }))
      : resourceColumns.map((item) => ({ id: item.id, name: item.name, date: day }));
  const overflow =
    view === 'day' &&
    (mode === 'provider' ? options.providers.length : options.operatories.length) > MAX_COLUMNS;
  const providerIndex = (id: string) => options.providers.findIndex((item) => item.id === id);
  const columnOf = (item: Appointment) =>
    view === 'week'
      ? columns.findIndex((column) => column.id === localDate(item.scheduledStart))
      : columns.findIndex(
          (column) => column.id === (mode === 'provider' ? item.providerId : item.operatoryId),
        );
  // Day columns are days of a virtual week; week columns are real dates.
  const dayKey = (index: number) =>
    view === 'week' ? (columns[index]?.id ?? '') : virtualDay(index);
  const place = (instant: string, index: number) =>
    view === 'week' ? instant : virtualStart(instant, index, zone);
  const readSlot = (value: string): Slot | null => {
    if (view === 'week') {
      const local = DateTime.fromISO(value, { setZone: true });
      return {
        date: local.toISODate() ?? '',
        time: local.toFormat('HH:mm'),
        resourceId: weekResourceId,
      };
    }
    const { columnIndex, time } = readVirtualStart(value);
    const column = columns[columnIndex];
    return column ? { date: currentDate, time, resourceId: column.id } : null;
  };

  const calendar = (() => {
    const providerFor = (index: number) =>
      options.providers.find(
        (item) => item.id === (view === 'week' ? weekResourceId : columns[index]?.id),
      );
    const openFor = (index: number) => {
      const practiceOpen = openIntervals(options.practiceHours, columns[index]?.date ?? day);
      const provider = mode === 'provider' ? providerFor(index) : undefined;
      return provider
        ? intersect(practiceOpen, openIntervals(provider.hours, columns[index]?.date ?? day))
        : practiceOpen;
    };
    const spans = visible.map((item) => ({
      start: toMinutes(dateTimeInput(item.scheduledStart, zone).slice(11)),
      end: toMinutes(dateTimeInput(item.scheduledEnd, zone).slice(11)) || 24 * 60,
    }));
    const axis = axisRange(
      columns.flatMap((column) => openIntervals(options.practiceHours, column.date)),
      spans,
    );
    const shading = columns.flatMap((_, index) =>
      closedIntervals(openFor(index), axis.start, axis.end).map((gap) => ({
        start: `${dayKey(index)}T${clock(gap.start)}`,
        end: `${dayKey(index)}T${clock(gap.end)}`,
        display: 'background' as const,
        classNames: ['closed-time'],
      })),
    );
    const marker =
      view === 'day' &&
      currentDate === options.today &&
      now.hour * 60 >= axis.start &&
      now.hour * 60 < axis.end
        ? columns.map((_, index) => ({
            start: `${virtualDay(index)}T${now.toFormat('HH:mm:ss')}`,
            end: `${virtualDay(index)}T${now.plus({ minutes: 1 }).toFormat('HH:mm:ss')}`,
            display: 'background' as const,
            classNames: ['now-line'],
          }))
        : [];
    // The not-yet-booked appointment, drawn where it would land. It can be dragged or stretched like a real one.
    const draftEvents = (() => {
      if (!editor || editor.previous || !draft || !(draft.durationMinutes >= 1)) return [];
      const start = resolveStart(draft.localStart, zone, draft.slotInstant);
      const startTime = start ? DateTime.fromISO(start, { zone }) : null;
      if (!start || !startTime?.isValid) return [];
      const index =
        view === 'week'
          ? (mode === 'provider' ? draft.providerId : draft.operatoryId) === weekResourceId
            ? columns.findIndex((column) => column.id === startTime.toISODate())
            : -1
          : columns.findIndex(
              (column) =>
                column.id === (mode === 'provider' ? draft.providerId : draft.operatoryId),
            );
      if (index < 0 || (view === 'day' && startTime.toISODate() !== currentDate)) return [];
      const end = startTime.plus({ minutes: draft.durationMinutes }).toISO() ?? start;
      return [
        {
          id: DRAFT_ID,
          title: draft.patientName || 'New appointment',
          start: place(start, index),
          end: place(end, index),
          editable: true,
          classNames: ['draft-event'],
        },
      ];
    })();
    const appointmentEvents = visible.flatMap((item) => {
      const index = columnOf(item);
      if (index < 0) return [];
      const color = providerColor(providerIndex(item.providerId));
      return [
        {
          id: item.id,
          title: `${item.patientName} · ${item.appointmentTypeName}`,
          start: place(item.scheduledStart, index),
          end: place(item.scheduledEnd, index),
          editable: item.status === 'Scheduled',
          backgroundColor: color.background,
          borderColor: color.border,
          textColor: '#1a3d31',
          classNames: [`visit-${item.status}`],
        },
      ];
    });
    return { axis, events: [...shading, ...marker, ...appointmentEvents, ...draftEvents] };
  })();

  const hiddenDays = [0, 1, 2, 3, 4, 5, 6].filter(
    (dow) => !weekDates.some((item) => item.weekday % 7 === dow),
  );

  function openView(next: 'day' | 'week') {
    setParams(next === 'week' ? { date: currentDate, view: 'week' } : { date: currentDate });
    setSelected(null);
  }

  function pickDate(next: string) {
    setParams(view === 'week' ? { date: next, view: 'week' } : { date: next });
    setSelected(null);
  }

  function newAppointment(slot?: Slot) {
    setNotice(null);
    setSelected(null);
    if (editor && !editor.previous) {
      // Already booking: a click moves the draft, and the patient and other choices stay.
      if (slot) {
        const start = `${slot.date}T${slot.time}`;
        setSlotRequest({
          nonce: (slotRequest?.nonce ?? 0) + 1,
          start,
          slotInstant: resolveStart(start, zone) ?? undefined,
          providerId: mode === 'provider' ? slot.resourceId : undefined,
          operatoryId: mode === 'operatory' ? slot.resourceId : undefined,
        });
      }
      return;
    }
    setSlotRequest(undefined);
    const start = `${slot?.date ?? currentDate}T${slot?.time ?? '09:00'}`;
    const resource = slot?.resourceId;
    setEditor({
      start,
      slotInstant: slot ? (resolveStart(start, zone) ?? undefined) : undefined,
      providerId: mode === 'provider' ? (resource ?? providerId) : providerId,
      operatoryId: mode === 'operatory' ? (resource ?? operatoryId) : operatoryId,
    });
  }

  function onSaved(item: Appointment) {
    const moving = !!editor?.previous;
    const savedDate = DateTime.fromISO(item.scheduledStart, { zone }).toISODate() ?? options.today;
    setEditor(null);
    setParams(view === 'week' ? { date: savedDate, view: 'week' } : { date: savedDate });
    if (providerId && item.providerId !== providerId) setProvider('');
    if (operatoryId && item.operatoryId !== operatoryId) setOperatory('');
    setSelected(item.id);
    setNotice({ kind: 'info', text: moving ? 'Appointment rescheduled.' : 'Appointment booked.' });
  }

  const move = useMutation({
    mutationFn: (input: { item: Appointment; values: Parameters<typeof saveAppointment>[0] }) =>
      saveAppointment(input.values, input.item),
  });

  function moveDraft(info: EventDropArg | EventResizeDoneArg) {
    const slot = readSlot(info.event.startStr);
    info.revert();
    if (!slot || !info.event.endStr) return;
    const start = `${slot.date}T${slot.time}`;
    setSlotRequest({
      nonce: (slotRequest?.nonce ?? 0) + 1,
      start,
      slotInstant: resolveStart(start, zone) ?? undefined,
      providerId: mode === 'provider' ? slot.resourceId : undefined,
      operatoryId: mode === 'operatory' ? slot.resourceId : undefined,
      durationMinutes: virtualMinutes(info.event.startStr, info.event.endStr),
    });
  }

  async function reschedule(info: EventDropArg | EventResizeDoneArg) {
    if (info.event.id === DRAFT_ID) {
      moveDraft(info);
      return;
    }
    const item = items.find((entry) => entry.id === info.event.id);
    const slot = readSlot(info.event.startStr);
    const scheduledStart = slot ? resolveStart(`${slot.date}T${slot.time}`, zone) : null;
    if (!item || !slot || !scheduledStart) {
      info.revert();
      setNotice({ kind: 'error', text: 'That time cannot be booked. Choose an unambiguous slot.' });
      return;
    }

    try {
      const saved = await move.mutateAsync({
        item,
        values: {
          patientId: item.patientId,
          providerId: mode === 'provider' ? slot.resourceId : item.providerId,
          operatoryId: mode === 'operatory' ? slot.resourceId : item.operatoryId,
          appointmentTypeId: item.appointmentTypeId,
          scheduledStart,
          durationMinutes: virtualMinutes(info.event.startStr, info.event.endStr),
          treatmentItemIds: item.treatments.filter((link) => link.active).map((link) => link.id),
        },
      });
      await invalidateTreatment(queryClient, saved.patientId);
      setNotice({
        kind: 'info',
        text: `${saved.patientName} moved to ${displayAppointmentDate(saved.scheduledStart, zone)}.`,
      });
    } catch (error) {
      info.revert();
      setNotice({
        kind: 'error',
        text: error instanceof ApiError ? error.message : 'Unable to move the appointment.',
      });
    }
  }

  const stepDays = view === 'week' ? 7 : 1;
  const heading =
    view === 'week'
      ? `${weekStart.toFormat('LLL d')} – ${weekStart.plus({ days: 6 }).toLocaleString(DateTime.DATE_MED)}`
      : day.toLocaleString(DateTime.DATE_HUGE);
  const calendarKey =
    view === 'week'
      ? `week-${weekStart.toISODate()}-${columns.length}`
      : `day-${mode}-${columns.map((item) => item.id).join()}`;
  const viewProps =
    view === 'week'
      ? {
          initialView: 'timeGridWeek',
          initialDate: weekStart.toISODate() ?? currentDate,
          hiddenDays,
          nowIndicator: true,
        }
      : {
          initialView: 'columns',
          initialDate: '2001-01-01',
          views: { columns: { type: 'timeGrid', duration: { days: columns.length } } },
          dayHeaderContent: (arg: { dow: number }) => columns[(arg.dow + 6) % 7]?.name ?? '',
          dayHeaderDidMount: (arg: { dow: number; el: HTMLElement }) => {
            // FullCalendar labels the cell with its virtual weekday; name the column instead.
            const name = columns[(arg.dow + 6) % 7]?.name;
            if (name) arg.el.querySelector('a')?.setAttribute('aria-label', name);
          },
        };

  return (
    <main
      className={`workspace-content schedule-workspace${editor || selected ? ' has-drawer' : ''}`}
    >
      <div className="page-heading">
        <div>
          <h1>Schedule</h1>
          <p className="muted">
            {heading} · {zone}
            {view === 'week' && weekResourceName ? ` · ${weekResourceName}` : ''}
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
            aria-label={view === 'week' ? 'Previous week' : 'Previous day'}
            onClick={() => pickDate(day.minus({ days: stepDays }).toISODate() ?? currentDate)}
          >
            <ChevronLeft size={17} aria-hidden="true" />
          </button>
          <button className="secondary-button" onClick={() => pickDate(options.today)}>
            Today
          </button>
          <button
            className="secondary-button"
            aria-label={view === 'week' ? 'Next week' : 'Next day'}
            onClick={() => pickDate(day.plus({ days: stepDays }).toISODate() ?? currentDate)}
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
          <div className="segmented" role="group" aria-label="Calendar range">
            {(['day', 'week'] as const).map((value) => (
              <button
                key={value}
                type="button"
                aria-pressed={view === value}
                onClick={() => openView(value)}
              >
                {value === 'day' ? 'Day' : 'Week'}
              </button>
            ))}
          </div>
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
              <option value="">{view === 'week' ? 'First provider' : 'All providers'}</option>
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
              <option value="">{view === 'week' ? 'First operatory' : 'All operatories'}</option>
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
      {overflow && (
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
      <section
        className="surface schedule-calendar"
        aria-label={view === 'week' ? 'Weekly calendar' : 'Daily calendar'}
      >
        {columns.length === 0 ? (
          <p className="muted">No active {mode}s to show.</p>
        ) : (
          <FullCalendar
            key={calendarKey}
            plugins={[timeGridPlugin, interactionPlugin, luxonPlugin]}
            timeZone={zone}
            {...viewProps}
            headerToolbar={false}
            allDaySlot={false}
            height="auto"
            slotMinTime={clock(calendar.axis.start)}
            slotMaxTime={clock(calendar.axis.end)}
            slotDuration={clock(SLOT_MINUTES)}
            slotLabelInterval="01:00:00"
            editable
            eventOverlap
            dateClick={(info) => {
              const slot = readSlot(info.dateStr);
              if (slot) newAppointment(slot);
            }}
            eventClick={(info) => {
              if (info.event.id === DRAFT_ID) return;
              setEditor(null);
              setSelected(info.event.id);
            }}
            eventDrop={(info) => void reschedule(info)}
            eventResize={(info) => void reschedule(info)}
            events={calendar.events}
            eventContent={(event) => {
              if (event.event.id === DRAFT_ID && draft) {
                return (
                  <>
                    <span className="schedule-event-time">{event.timeText}</span>
                    <strong>{draft.patientName || 'Choose a patient'}</strong>
                    <span>{draft.appointmentTypeName || 'Draft, not booked'}</span>
                  </>
                );
              }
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
                  {item.status === 'Scheduled' && item.confirmedAt && (
                    <span
                      className="confirmed-mark"
                      title={`Confirmed by ${item.confirmedVia ?? 'patient'}`}
                    >
                      ✓ Confirmed
                    </span>
                  )}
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
              key={editor.previous?.id ?? 'new'}
              input={editor}
              slotRequest={slotRequest}
              onDraft={setDraft}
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
