import { Plus, Trash2 } from 'lucide-react';
import { weekdays, type WeeklyHours } from './practice-api';

export function WeeklyHoursFields({
  hours,
  update,
  prefix,
}: {
  hours: WeeklyHours[];
  update: (hours: WeeklyHours[]) => void;
  prefix: string;
}) {
  function change(index: number, patch: Partial<WeeklyHours>) {
    update(hours.map((item, current) => (current === index ? { ...item, ...patch } : item)));
  }

  return (
    <fieldset className="schedule-fields">
      <legend>Weekly hours</legend>
      {!hours.length && <p className="muted">No hours configured.</p>}
      {hours.map((item, index) => (
        <div className="hours-row" key={index}>
          <div className="field">
            <label htmlFor={`${prefix}-day-${index}`}>Day</label>
            <select
              id={`${prefix}-day-${index}`}
              value={item.dayOfWeek}
              onChange={(event) => {
                const day = weekdays.find((value) => value === event.target.value);
                if (day) change(index, { dayOfWeek: day });
              }}
            >
              {weekdays.map((day) => (
                <option key={day}>{day}</option>
              ))}
            </select>
          </div>
          <div className="field">
            <label htmlFor={`${prefix}-start-${index}`}>Opens</label>
            <input
              id={`${prefix}-start-${index}`}
              type="time"
              required
              value={item.localStart.slice(0, 5)}
              onChange={(event) => change(index, { localStart: event.target.value })}
            />
          </div>
          <div className="field">
            <label htmlFor={`${prefix}-end-${index}`}>Closes</label>
            <input
              id={`${prefix}-end-${index}`}
              type="time"
              required
              value={item.localEnd.slice(0, 5)}
              onChange={(event) => change(index, { localEnd: event.target.value })}
            />
          </div>
          <button
            className="hours-remove"
            type="button"
            title="Remove these hours"
            aria-label={`Remove hours row ${index + 1}`}
            onClick={() => update(hours.filter((_, current) => current !== index))}
          >
            <Trash2 size={16} aria-hidden="true" />
          </button>
        </div>
      ))}
      <button
        className="secondary-button"
        type="button"
        onClick={() => {
          const freeDay = weekdays.find((day) => hours.every((item) => item.dayOfWeek !== day));
          update([
            ...hours,
            { dayOfWeek: freeDay ?? 'Monday', localStart: '08:00', localEnd: '17:00' },
          ]);
        }}
      >
        <Plus size={16} aria-hidden="true" /> Add hours
      </button>
    </fieldset>
  );
}
