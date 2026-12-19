import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { ChevronLeft, ChevronRight, X } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { Link } from 'react-router';
import { z } from 'zod';
import { writeJson } from '../../lib/http';
import { loadRecallList, recallKeys } from '../recall/recall-api';
import { listUnscheduled } from '../treatments/treatment-api';
import { PatientPicker } from './AppointmentEditor';
import {
  findOpenings,
  scheduleBlock,
  type ScheduleOptions,
  type SuggestedSlot,
} from './schedule-api';

/** A small month calendar for jumping to a date. Days the practice is closed are dimmed. */
export function MiniMonth({
  value,
  today,
  openDays,
  onPick,
}: {
  value: string;
  today: string;
  openDays: Set<number>;
  onPick: (date: string) => void;
}) {
  const [month, setMonth] = useState(() => DateTime.fromISO(value).startOf('month'));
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
          ].join(' ');
          return (
            <button
              key={iso}
              className={classes}
              onClick={() => onPick(iso)}
              aria-label={item.toLocaleString(DateTime.DATE_HUGE)}
            >
              {item.day}
            </button>
          );
        })}
      </div>
    </div>
  );
}

export type FindRequest = {
  patientId?: string;
  patientName?: string;
  typeId?: string;
  minutes?: number;
  treatmentId?: string;
};

/** Accepted treatment and due recalls that still need a visit, each with a quick way to find a time. */
export function ToBook({
  panel,
  setPanel,
  find,
  book,
}: {
  panel: 'treatment' | 'recall';
  setPanel: (panel: 'treatment' | 'recall') => void;
  find: (request: FindRequest) => void;
  book: (request: { patientId: string; minutes: number; treatmentId: string }) => void;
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
                    })
                  }
                >
                  Find a time
                </button>
                <button
                  className="text-button"
                  onClick={() =>
                    book({
                      patientId: item.patientId,
                      minutes: item.durationMinutes,
                      treatmentId: item.id,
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
                    })
                  }
                >
                  Find a time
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

/** Search for openings by patient, type, provider, weekdays and time of day. Picking a result opens the booking form. */
export function FindTime({
  options,
  initial,
  close,
  pick,
}: {
  options: ScheduleOptions;
  initial: FindRequest;
  close: () => void;
  pick: (
    slot: SuggestedSlot,
    search: { patientId: string; typeId: string; minutes: number; treatmentId?: string },
  ) => void;
}) {
  const zone = options.timezone;
  const [patient, setPatient] = useState(
    initial.patientId ? { id: initial.patientId, name: initial.patientName ?? 'Patient' } : null,
  );
  const [typeId, setTypeId] = useState(initial.typeId ?? options.appointmentTypes[0]?.id ?? '');
  const type = options.appointmentTypes.find((item) => item.id === typeId);
  const [minutes, setMinutes] = useState(initial.minutes ?? type?.defaultDurationMinutes ?? 30);
  const [providerId, setProviderId] = useState('');
  const [weekdays, setWeekdays] = useState<number[]>([1, 2, 3, 4, 5]);
  const [window, setWindow] = useState<keyof typeof windows>('any');
  const [custom, setCustom] = useState({ from: '08:00', to: '17:00' });
  const [weeks, setWeeks] = useState(4);
  const [submitted, setSubmitted] = useState(0);
  const timeFrom = window === 'custom' ? custom.from : windows[window].from;
  const timeTo = window === 'custom' ? custom.to : windows[window].to;
  const search = {
    patientId: patient?.id ?? '',
    appointmentTypeId: typeId,
    durationMinutes: minutes,
    providerId,
    operatoryId: '',
    weekdays,
    timeFrom,
    timeTo,
    weeks,
  };
  const results = useQuery({
    queryKey: ['openings', search, submitted],
    queryFn: ({ signal }) => findOpenings(search, signal),
    enabled: submitted > 0 && !!patient && !!typeId,
  });
  const byDay = new Map<string, SuggestedSlot[]>();
  for (const slot of results.data ?? []) {
    const key = DateTime.fromISO(slot.start, { zone }).toISODate() ?? '';
    byDay.set(key, [...(byDay.get(key) ?? []), slot]);
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    setSubmitted((value) => value + 1);
  }

  return (
    <section className="find-time" aria-label="Find a time">
      <div className="section-heading">
        <h2>Find a time</h2>
        <button className="icon-button" aria-label="Close Find a time" onClick={close}>
          <X size={16} />
        </button>
      </div>
      <form onSubmit={submit} className="find-time-form">
        {patient ? (
          <p className="find-time-patient">
            <strong>{patient.name}</strong>{' '}
            <button type="button" className="text-button" onClick={() => setPatient(null)}>
              Change
            </button>
          </p>
        ) : (
          <PatientPicker id="find-time-patient" onPick={setPatient} />
        )}
        <label>
          Appointment type
          <select
            value={typeId}
            onChange={(event) => {
              setTypeId(event.target.value);
              const next = options.appointmentTypes.find((item) => item.id === event.target.value);
              if (next) setMinutes(next.defaultDurationMinutes);
            }}
          >
            {options.appointmentTypes.map((item) => (
              <option key={item.id} value={item.id}>
                {item.name}
              </option>
            ))}
          </select>
        </label>
        <div className="find-time-row">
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
        </div>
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
        <label>
          Look ahead
          <select value={weeks} onChange={(event) => setWeeks(Number(event.target.value))}>
            <option value={2}>2 weeks</option>
            <option value={4}>4 weeks</option>
            <option value={8}>8 weeks</option>
          </select>
        </label>
        <button className="primary-button" disabled={!patient || !typeId || weekdays.length === 0}>
          Search
        </button>
      </form>
      {results.isFetching && <p role="status">Searching…</p>}
      {results.isError && (
        <p className="error" role="alert">
          {results.error.message}
        </p>
      )}
      {results.data && results.data.length === 0 && (
        <p className="muted">No openings match. Try more days or a wider time.</p>
      )}
      <div className="find-time-results">
        {[...byDay.entries()].map(([date, slots]) => (
          <div key={date}>
            <h3>{DateTime.fromISO(date).toFormat('cccc, LLL d')}</h3>
            <ul>
              {slots.map((slot) => (
                <li key={slot.start + slot.providerId}>
                  <button
                    className="slot-button"
                    onClick={() =>
                      patient &&
                      pick(slot, {
                        patientId: patient.id,
                        typeId,
                        minutes,
                        treatmentId: initial.treatmentId,
                      })
                    }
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
