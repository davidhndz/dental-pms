import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { ChevronLeft, ChevronRight, X } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';
import { z } from 'zod';
import { writeJson } from '../../lib/http';
import { loadRecallList, recallKeys } from '../recall/recall-api';
import { listUnscheduled } from '../treatments/treatment-api';
import { PatientPicker } from './AppointmentEditor';
import { getPatient } from '../patients/patient-api';
import {
  findOpenDays,
  findOpenings,
  scheduleBlock,
  searchWindow,
  startParam,
  type ScheduleOptions,
  type SuggestedSlot,
  type WhenChoice,
} from './schedule-api';

/** A small month calendar for jumping to a date. Days the practice is closed are dimmed. */
export function MiniMonth({
  value,
  today,
  openDays,
  onPick,
  openings,
  onMonth,
  minDate,
}: {
  value: string;
  today: string;
  openDays: Set<number>;
  onPick: (date: string) => void;
  /** Open start times per day: shades days as wide open, a few left, or full. */
  openings?: Map<string, number>;
  onMonth?: (monthStart: string) => void;
  /** Days before this can't be picked. */
  minDate?: string;
}) {
  const [month, setMonthState] = useState(() => DateTime.fromISO(value).startOf('month'));
  const setMonth = (next: typeof month) => {
    setMonthState(next);
    onMonth?.(next.toISODate() ?? '');
  };
  const first = month.startOf('week');
  const days = Array.from({ length: 42 }, (_, index) => first.plus({ days: index }));
  return (
    <div className="mini-month">
      <div className="mini-month-head">
        <button aria-label="Previous month" onClick={() => setMonth(month.minus({ months: 1 }))}>
          <ChevronLeft size={15} />
        </button>
        <strong>{month.toFormat('LLLL yyyy')}</strong>
        <button aria-label="Next month" onClick={() => setMonth(month.plus({ months: 1 }))}>
          <ChevronRight size={15} />
        </button>
      </div>
      <div className="mini-month-grid" role="grid" aria-label="Choose a date">
        {['M', 'T', 'W', 'T', 'F', 'S', 'S'].map((label, index) => (
          <span key={index} className="mini-month-dow">
            {label}
          </span>
        ))}
        {days.map((item) => {
          const iso = item.toISODate() ?? '';
          const classes = [
            item.month !== month.month ? 'other' : '',
            iso === value ? 'selected' : '',
            iso === today ? 'today' : '',
            openDays.size && !openDays.has(item.weekday % 7) ? 'closed' : '',
            openings ? openness(openings.get(iso) ?? 0) : '',
          ].join(' ');
          const count = openings?.get(iso);
          const label = item.toLocaleString(DateTime.DATE_HUGE);
          return (
            <button
              key={iso}
              className={classes}
              disabled={!!minDate && iso < minDate}
              onClick={() => onPick(iso)}
              aria-label={
                openings ? `${label}, ${count ? `${count} open times` : 'no open times'}` : label
              }
            >
              {item.day}
            </button>
          );
        })}
      </div>
    </div>
  );
}

function openness(count: number) {
  if (count === 0) return 'open-none';
  return count < 6 ? 'open-few' : 'open-many';
}

export type FindRequest = {
  patientId?: string;
  patientName?: string;
  typeId?: string;
  minutes?: number;
  treatmentId?: string;
  /** What is being booked, shown at the top: "Composite restoration" or "Hygiene recall". */
  reason?: string;
  /** A recall's due date: the search starts there. */
  dueOn?: string;
};

/** Accepted treatment and due recalls that still need a visit. Book opens the Book a visit panel filled in. */
export function ToBook({
  panel,
  setPanel,
  find,
}: {
  panel: 'treatment' | 'recall';
  setPanel: (panel: 'treatment' | 'recall') => void;
  find: (request: FindRequest) => void;
}) {
  const treatment = useQuery({
    queryKey: ['treatment-worklist', 1],
    queryFn: ({ signal }) => listUnscheduled(signal, 1),
    enabled: panel === 'treatment',
  });
  const recall = useQuery({
    queryKey: recallKeys.list(30, false),
    queryFn: ({ signal }) => loadRecallList(30, false, signal),
    enabled: panel === 'recall',
  });
  return (
    <section className="to-book" aria-label="To book">
      <h2>To book</h2>
      <div className="segmented" role="group" aria-label="To book list">
        <button aria-pressed={panel === 'treatment'} onClick={() => setPanel('treatment')}>
          Treatment
          {treatment.data
            ? ` (${treatment.data.items.length}${treatment.data.hasMore ? '+' : ''})`
            : ''}
        </button>
        <button aria-pressed={panel === 'recall'} onClick={() => setPanel('recall')}>
          Recall due
        </button>
      </div>
      {panel === 'treatment' && (
        <ul className="to-book-list">
          {treatment.isPending && <li className="muted">Loading…</li>}
          {treatment.data?.items.length === 0 && <li className="muted">Nothing waiting.</li>}
          {treatment.data?.items.map((item) => (
            <li key={item.id}>
              <Link to={`/patients/${item.patientId}`}>{item.patientName}</Link>
              <span className="muted">
                {item.procedureName} · {item.durationMinutes} min
              </span>
              <div className="to-book-actions">
                <button
                  className="text-button"
                  onClick={() =>
                    find({
                      patientId: item.patientId,
                      patientName: item.patientName,
                      minutes: item.durationMinutes,
                      treatmentId: item.id,
                      reason: item.procedureName,
                    })
                  }
                >
                  Book
                </button>
              </div>
            </li>
          ))}
        </ul>
      )}
      {panel === 'recall' && (
        <ul className="to-book-list">
          {recall.isPending && <li className="muted">Loading…</li>}
          {recall.data?.length === 0 && (
            <li className="muted">No recalls due in the next 30 days.</li>
          )}
          {recall.data?.map((item) => (
            <li key={`${item.patientId}-${item.recallTypeId}`}>
              <Link to={`/patients/${item.patientId}`}>{item.patientName}</Link>
              <span className="muted">
                {item.recallName} · due{' '}
                {DateTime.fromISO(item.dueOn).toLocaleString(DateTime.DATE_MED)}
                {item.daysOverdue > 0 ? ` · ${item.daysOverdue} days overdue` : ''}
              </span>
              <div className="to-book-actions">
                <button
                  className="text-button"
                  onClick={() =>
                    find({
                      patientId: item.patientId,
                      patientName: item.patientName,
                      typeId: item.appointmentTypeId ?? undefined,
                      reason: item.recallName,
                      dueOn: item.dueOn,
                    })
                  }
                >
                  Book
                </button>
              </div>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

const dayNames = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const windows = {
  any: { label: 'Any time', from: undefined, to: undefined },
  morning: { label: 'Morning', from: undefined, to: '12:00' },
  afternoon: { label: 'Afternoon', from: '12:00', to: undefined },
  custom: { label: 'Custom', from: undefined, to: undefined },
} as const;

const whenChoices: { key: WhenChoice; label: string }[] = [
  { key: 'soonest', label: 'Soonest' },
  { key: '1w', label: '1 week' },
  { key: '2w', label: '2 weeks' },
  { key: '1m', label: '1 month' },
  { key: '3m', label: '3 months' },
  { key: '6m', label: '6 months' },
  { key: 'date', label: 'See open days' },
];

/**
 * Book a visit: who and what, when, then pick a time. Openings come from the same rules as booking and refresh as the
 * choices change. Picking a time opens the booking form ready to confirm.
 */
export function FindTime({
  options,
  initial,
  close,
  pick,
  manual,
}: {
  options: ScheduleOptions;
  initial: FindRequest;
  close: () => void;
  pick: (
    slot: SuggestedSlot,
    search: { patientId: string; typeId: string; minutes: number; treatmentId?: string },
  ) => void;
  /** Open the booking form to place the visit on the calendar by hand. */
  manual: (search: {
    patientId?: string;
    typeId: string;
    minutes: number;
    treatmentId?: string;
  }) => void;
}) {
  const zone = options.timezone;
  const today = options.today;
  const [picked, setPatient] = useState<{ id: string; name: string } | null>(
    initial.patientId && initial.patientName
      ? { id: initial.patientId, name: initial.patientName }
      : null,
  );
  // A link from the patient's page brings only the id; look the name up.
  const [usePreset, setUsePreset] = useState(!!initial.patientId && !initial.patientName);
  const preset = useQuery({
    queryKey: ['patient', initial.patientId],
    queryFn: ({ signal }) => getPatient(initial.patientId ?? '', signal),
    enabled: usePreset,
  });
  const patient =
    picked ??
    (usePreset && preset.data?.active
      ? { id: preset.data.id, name: `${preset.data.firstName} ${preset.data.lastName}` }
      : null);
  const [typeId, setTypeId] = useState(initial.typeId ?? options.appointmentTypes[0]?.id ?? '');
  const type = options.appointmentTypes.find((item) => item.id === typeId);
  const [minutes, setMinutes] = useState(initial.minutes ?? type?.defaultDurationMinutes ?? 30);
  const [providerId, setProviderId] = useState('');
  const [weekdays, setWeekdays] = useState<number[]>([1, 2, 3, 4, 5]);
  const [window, setWindow] = useState<keyof typeof windows>('any');
  const [custom, setCustom] = useState({ from: '08:00', to: '17:00' });
  const [when, setWhen] = useState<WhenChoice>(initial.dueOn ? 'due' : 'soonest');
  const [date, setDate] = useState(today);
  const [month, setMonth] = useState(DateTime.fromISO(today).startOf('month').toISODate() ?? today);
  const [page, setPage] = useState(0);
  const [moreOptions, setMoreOptions] = useState(false);
  const timeFrom = window === 'custom' ? custom.from : windows[window].from;
  const timeTo = window === 'custom' ? custom.to : windows[window].to;
  const span = searchWindow(when, today, page, initial.dueOn, date);
  const search = {
    patientId: patient?.id ?? '',
    appointmentTypeId: typeId,
    durationMinutes: minutes,
    providerId,
    operatoryId: '',
    weekdays: span.oneDay ? [] : weekdays,
    timeFrom,
    timeTo,
    from: startParam(span.start, today, zone),
    days: span.days,
    perDay: span.oneDay ? null : 3,
  };
  const ready = !!patient && !!typeId && minutes >= 5 && (span.oneDay || weekdays.length > 0);
  const results = useQuery({
    queryKey: ['openings', search],
    queryFn: ({ signal }) => findOpenings(search, signal),
    enabled: ready,
  });
  // Shade the month being looked at; the first month starts today so past days stay out.
  const monthStart = month < today ? today : month;
  const monthSearch = {
    ...search,
    weekdays: [],
    from: startParam(monthStart, today, zone),
    // Whole days from the first shaded day to the end of the month.
    days:
      Math.round(
        DateTime.fromISO(month)
          .endOf('month')
          .startOf('day')
          .diff(DateTime.fromISO(monthStart), 'days').days,
      ) + 1,
  };
  const shading = useQuery({
    queryKey: ['open-days', monthSearch],
    queryFn: ({ signal }) => findOpenDays(monthSearch, signal),
    enabled: ready && when === 'date',
  });
  const slots = (results.data ?? []).filter(
    (slot) => !span.oneDay || DateTime.fromISO(slot.start, { zone }).toISODate() === span.start,
  );
  const byDay = new Map<string, SuggestedSlot[]>();
  for (const slot of slots) {
    const key = DateTime.fromISO(slot.start, { zone }).toISODate() ?? '';
    byDay.set(key, [...(byDay.get(key) ?? []), slot]);
  }
  const rangeEnd = DateTime.fromISO(span.start).plus({ days: span.days - 1 });
  const rangeText = `${DateTime.fromISO(span.start).toFormat('LLL d')} – ${rangeEnd.toFormat('LLL d')}`;
  const choices = initial.dueOn
    ? [
        {
          key: 'due' as const,
          label: `Due ${DateTime.fromISO(initial.dueOn).toFormat('LLL d')}`,
        },
        ...whenChoices,
      ]
    : whenChoices;
  const choose = (next: WhenChoice) => {
    setWhen(next);
    setPage(0);
  };
  const searchFor = { typeId, minutes, treatmentId: initial.treatmentId };

  return (
    <section className="find-time" aria-label="Book a visit">
      <div className="section-heading">
        <h2>Book a visit</h2>
        <button className="icon-button" aria-label="Close Book a visit" onClick={close}>
          <X size={16} />
        </button>
      </div>
      <div className="find-time-form">
        {patient ? (
          <p className="find-time-patient">
            <strong>{patient.name}</strong>
            {initial.reason ? <span className="muted"> · {initial.reason}</span> : null}{' '}
            <button
              type="button"
              className="text-button"
              onClick={() => {
                setPatient(null);
                setUsePreset(false);
              }}
            >
              Change
            </button>
          </p>
        ) : usePreset && preset.isPending ? (
          <p role="status">Loading patient…</p>
        ) : (
          <PatientPicker
            id="find-time-patient"
            onPick={(next) => {
              setPatient(next);
              setUsePreset(false);
            }}
          />
        )}
        <div className="find-time-row">
          <label>
            Visit
            <select
              value={typeId}
              onChange={(event) => {
                setTypeId(event.target.value);
                const next = options.appointmentTypes.find(
                  (item) => item.id === event.target.value,
                );
                if (next && !initial.treatmentId) setMinutes(next.defaultDurationMinutes);
              }}
            >
              {options.appointmentTypes.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.name}
                </option>
              ))}
            </select>
          </label>
          <label>
            Minutes
            <input
              type="number"
              min={5}
              max={480}
              step={5}
              value={minutes}
              onChange={(event) => setMinutes(Number(event.target.value))}
            />
          </label>
        </div>
        <fieldset className="when-choices" aria-label="When">
          <legend>When</legend>
          {choices.map((item) => (
            <button
              type="button"
              key={item.key}
              aria-pressed={when === item.key}
              onClick={() => choose(item.key)}
            >
              {item.label}
            </button>
          ))}
        </fieldset>
        {when === 'date' && (
          <>
            <MiniMonth
              value={date}
              today={today}
              openDays={new Set()}
              minDate={today}
              openings={shading.data}
              onMonth={setMonth}
              onPick={(next) => {
                setDate(next);
                setPage(0);
              }}
            />
            {ready && (
              <p className="open-day-legend muted">
                <span className="open-many-swatch" /> Wide open <span className="open-few-swatch" />{' '}
                A few times <span className="open-none-swatch" /> Full or closed
              </p>
            )}
          </>
        )}
        <button
          type="button"
          className="text-button more-options"
          aria-expanded={moreOptions}
          onClick={() => setMoreOptions(!moreOptions)}
        >
          {moreOptions ? 'Fewer options' : 'Provider, days and time of day'}
        </button>
        {moreOptions && (
          <>
            <label>
              Provider
              <select value={providerId} onChange={(event) => setProviderId(event.target.value)}>
                <option value="">Any</option>
                {options.providers.map((item) => (
                  <option key={item.id} value={item.id}>
                    {item.name}
                  </option>
                ))}
              </select>
            </label>
            {when !== 'date' && (
              <fieldset className="weekday-picker">
                <legend>Days</legend>
                {[1, 2, 3, 4, 5, 6, 0].map((day) => (
                  <label key={day} className={weekdays.includes(day) ? 'on' : ''}>
                    <input
                      type="checkbox"
                      checked={weekdays.includes(day)}
                      onChange={() =>
                        setWeekdays((current) =>
                          current.includes(day)
                            ? current.filter((item) => item !== day)
                            : [...current, day],
                        )
                      }
                    />
                    {dayNames[day]}
                  </label>
                ))}
              </fieldset>
            )}
            <fieldset className="segmented time-window" aria-label="Time of day">
              {(Object.keys(windows) as (keyof typeof windows)[]).map((key) => (
                <button
                  type="button"
                  key={key}
                  aria-pressed={window === key}
                  onClick={() => setWindow(key)}
                >
                  {windows[key].label}
                </button>
              ))}
            </fieldset>
            {window === 'custom' && (
              <div className="find-time-row">
                <label>
                  From
                  <input
                    type="time"
                    value={custom.from}
                    onChange={(event) => setCustom({ ...custom, from: event.target.value })}
                  />
                </label>
                <label>
                  To
                  <input
                    type="time"
                    value={custom.to}
                    onChange={(event) => setCustom({ ...custom, to: event.target.value })}
                  />
                </label>
              </div>
            )}
          </>
        )}
      </div>
      {!patient && !(usePreset && preset.isPending) && (
        <p className="muted">Choose a patient to see open times.</p>
      )}
      {ready && (
        <div className="find-time-range">
          <strong>
            {span.oneDay
              ? `Open on ${DateTime.fromISO(span.start).toFormat('cccc, LLL d')}`
              : rangeText}
          </strong>
          {!span.oneDay && (
            <span className="inline-actions">
              {page > 0 && (
                <button type="button" className="text-button" onClick={() => setPage(page - 1)}>
                  Earlier
                </button>
              )}
              <button type="button" className="text-button" onClick={() => setPage(page + 1)}>
                Later
              </button>
            </span>
          )}
        </div>
      )}
      {results.isFetching && <p role="status">Searching…</p>}
      {results.isError && (
        <p className="error" role="alert">
          {results.error.message}
        </p>
      )}
      {ready && results.data && slots.length === 0 && (
        <p className="muted">
          {span.oneDay
            ? 'Nothing open that day. Pick a shaded day.'
            : 'Nothing open in these weeks. Try Later or a wider time.'}
        </p>
      )}
      <div className="find-time-results">
        {[...byDay.entries()].map(([day, list]) => (
          <div key={day}>
            <h3>{DateTime.fromISO(day).toFormat('cccc, LLL d')}</h3>
            <ul>
              {list.map((slot) => (
                <li key={slot.start + slot.providerId}>
                  <button
                    className="slot-button"
                    onClick={() => patient && pick(slot, { patientId: patient.id, ...searchFor })}
                  >
                    <strong>{DateTime.fromISO(slot.start, { zone }).toFormat('h:mm a')}</strong>
                    <span>
                      {slot.providerName} · {slot.operatoryName}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          </div>
        ))}
      </div>
      <button
        type="button"
        className="text-button"
        onClick={() => manual({ patientId: patient?.id, ...searchFor })}
      >
        Place it on the calendar yourself
      </button>
    </section>
  );
}

/** Block lunch, a meeting or time off for one provider or operatory. */
export function BlockTime({
  options,
  date,
  close,
  done,
}: {
  options: ScheduleOptions;
  date: string;
  close: () => void;
  done: (message: string) => void;
}) {
  const queryClient = useQueryClient();
  const [owner, setOwner] = useState(options.providers[0] ? `p:${options.providers[0].id}` : '');
  const [day, setDay] = useState(date);
  const [from, setFrom] = useState('12:00');
  const [to, setTo] = useState('13:00');
  const [reason, setReason] = useState('Lunch');
  const save = useMutation({
    mutationFn: () => {
      const start = DateTime.fromISO(`${day}T${from}`, { zone: options.timezone }).toISO();
      const end = DateTime.fromISO(`${day}T${to}`, { zone: options.timezone }).toISO();
      return writeJson(
        '/schedule/blocks',
        'POST',
        {
          providerId: owner.startsWith('p:') ? owner.slice(2) : null,
          operatoryId: owner.startsWith('o:') ? owner.slice(2) : null,
          start,
          end,
          reason,
        },
        scheduleBlock,
      );
    },
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['schedule-blocks'] });
      done(`Blocked ${from}–${to} for ${reason.toLowerCase()}.`);
    },
  });
  return (
    <section className="find-time" aria-label="Block time">
      <div className="section-heading">
        <h2>Block time</h2>
        <button className="icon-button" aria-label="Close Block time" onClick={close}>
          <X size={16} />
        </button>
      </div>
      <form
        className="find-time-form"
        onSubmit={(event) => {
          event.preventDefault();
          save.mutate();
        }}
      >
        <label>
          For
          <select value={owner} onChange={(event) => setOwner(event.target.value)}>
            <optgroup label="Providers">
              {options.providers.map((item) => (
                <option key={item.id} value={`p:${item.id}`}>
                  {item.name}
                </option>
              ))}
            </optgroup>
            <optgroup label="Operatories">
              {options.operatories.map((item) => (
                <option key={item.id} value={`o:${item.id}`}>
                  {item.name}
                </option>
              ))}
            </optgroup>
          </select>
        </label>
        <label>
          Date
          <input
            type="date"
            value={day}
            onChange={(event) => setDay(event.target.value)}
            required
          />
        </label>
        <div className="find-time-row">
          <label>
            From
            <input
              type="time"
              value={from}
              onChange={(event) => setFrom(event.target.value)}
              required
            />
          </label>
          <label>
            To
            <input
              type="time"
              value={to}
              onChange={(event) => setTo(event.target.value)}
              required
            />
          </label>
        </div>
        <label>
          Reason
          <input
            value={reason}
            maxLength={200}
            onChange={(event) => setReason(event.target.value)}
            required
          />
        </label>
        {save.isError && (
          <p className="error" role="alert">
            {save.error.message}
          </p>
        )}
        <button className="primary-button" disabled={save.isPending}>
          Block time
        </button>
      </form>
    </section>
  );
}

export const blockList = z.array(scheduleBlock);
