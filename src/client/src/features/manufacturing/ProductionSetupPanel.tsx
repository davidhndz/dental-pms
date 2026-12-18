import { useState } from 'react';
import { resolveStart, displayAppointmentDate } from '../scheduling/schedule-time';
import { weekdays } from '../practice/practice-api';
import { productionPost, productionPut, type ProductionSetup } from './production-api';
import { Choice, field, readForm, type Submit } from './production-form';

type Equipment = ProductionSetup['printers'][number] | ProductionSetup['stations'][number];

export function ProductionSetupPanel({
  setup,
  submit,
}: {
  setup: ProductionSetup;
  submit: Submit;
}) {
  const [staffId, setStaffId] = useState('');
  const [task, setTask] = useState('Setup');
  const [resourceId, setResourceId] = useState('');
  const [day, setDay] = useState('Monday');
  const [error, setError] = useState('');
  const tags = setup.qualifications
    .filter((item) => item.staffId === staffId && item.taskType === task)
    .map((item) => item.compatibilityTag)
    .join(', ');
  const hours = setup.hours.filter(
    (item) => item.resourceId === resourceId && item.dayOfWeek === day,
  );
  const hourValues = hours
    .map((item) => `${item.localStart.slice(0, 5)}-${item.localEnd.slice(0, 5)}`)
    .join(', ');
  const resources = [...setup.printers, ...setup.stations, ...setup.staff].map((item) => ({
    id: item.resourceId,
    name: item.name,
  }));

  return (
    <>
      <section className="panel">
        <h2>Printers</h2>
        {setup.printers.map((item) => (
          <EquipmentEditor key={item.id} kind="printers" item={item} submit={submit} />
        ))}
        <details>
          <summary>Add printer</summary>
          <EquipmentEditor kind="printers" submit={submit} />
        </details>
      </section>
      <section className="panel">
        <h2>Post-processing stations</h2>
        {setup.stations.map((item) => (
          <EquipmentEditor key={item.id} kind="stations" item={item} submit={submit} />
        ))}
        <details>
          <summary>Add station</summary>
          <EquipmentEditor kind="stations" submit={submit} />
        </details>
      </section>
      <section className="panel">
        <h2>Staff qualifications</h2>
        <form
          className="production-form"
          onSubmit={(event) => {
            const data = readForm(event);
            submit(() =>
              productionPut(`staff/${staffId}/qualifications`, {
                taskType: task,
                tags: readTags(field(data, 'tags')),
              }),
            );
          }}
        >
          <label>
            Staff
            <select required value={staffId} onChange={(event) => setStaffId(event.target.value)}>
              <option value="">Select staff</option>
              {setup.staff.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.name}
                </option>
              ))}
            </select>
          </label>
          <label>
            Task
            <select value={task} onChange={(event) => setTask(event.target.value)}>
              <option value="Setup">Setup</option>
              <option value="Unload">Unload</option>
              <option value="PostProcess">Post-processing</option>
            </select>
          </label>
          <label>
            Qualified tags, separated by commas
            <input key={`${staffId}-${task}-${tags}`} name="tags" defaultValue={tags} />
          </label>
          <button className="primary-button">Save qualifications</button>
        </form>
      </section>
      <section className="panel">
        <h2>Resource availability</h2>
        <form
          className="production-form"
          onSubmit={(event) => {
            const data = readForm(event);
            const intervals = readTags(field(data, 'hours'));
            if (intervals.some((interval) => !/^\d{2}:\d{2}-\d{2}:\d{2}$/.test(interval))) {
              return setError('Use HH:MM-HH:MM for each interval.');
            }
            setError('');
            const nextHours = intervals.map((interval) => {
              const [start, end] = interval.split('-');
              return { start: `${start}:00`, end: `${end}:00` };
            });
            submit(() => productionPut(`resources/${resourceId}/hours`, { day, hours: nextHours }));
          }}
        >
          <label>
            Resource
            <select
              required
              value={resourceId}
              onChange={(event) => setResourceId(event.target.value)}
            >
              <option value="">Select resource</option>
              {resources.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.name}
                </option>
              ))}
            </select>
          </label>
          <label>
            Day
            <select value={day} onChange={(event) => setDay(event.target.value)}>
              {weekdays.map((item) => (
                <option key={item}>{item}</option>
              ))}
            </select>
          </label>
          <label>
            Open intervals ({setup.timezone})
            <input
              key={`${resourceId}-${day}-${hourValues}`}
              name="hours"
              placeholder="09:00-12:00, 13:00-17:00"
              defaultValue={hourValues}
            />
          </label>
          <button className="primary-button">Save hours</button>
        </form>
        <h3>Unavailable time</h3>
        <form
          className="production-form"
          onSubmit={(event) => {
            const data = readForm(event);
            const start = resolveStart(field(data, 'start'), setup.timezone);
            const end = resolveStart(field(data, 'end'), setup.timezone);
            if (!start || !end) return setError('Enter unambiguous local start and end times.');
            setError('');
            submit(() =>
              productionPost(`resources/${field(data, 'resource')}/unavailable`, {
                start,
                end,
                reason: field(data, 'reason'),
              }),
            );
          }}
        >
          <Choice label="Affected resource" name="resource" items={resources} />
          <label>
            Unavailable from
            <input type="datetime-local" name="start" required />
          </label>
          <label>
            Unavailable until
            <input type="datetime-local" name="end" required />
          </label>
          <label>
            Reason
            <input name="reason" required maxLength={200} />
          </label>
          <button className="primary-button">Block time</button>
        </form>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        {setup.unavailable.length > 0 && (
          <ul className="record-list">
            {setup.unavailable.map((block) => (
              <li key={block.id}>
                {resources.find((item) => item.id === block.resourceId)?.name} · {block.reason} ·{' '}
                {displayAppointmentDate(block.startAt, setup.timezone)} to{' '}
                {displayAppointmentDate(block.endAt, setup.timezone)}
              </li>
            ))}
          </ul>
        )}
      </section>
    </>
  );
}

function EquipmentEditor({
  kind,
  item,
  submit,
}: {
  kind: 'printers' | 'stations';
  item?: Equipment;
  submit: Submit;
}) {
  return (
    <form
      className="production-form"
      onSubmit={(event) => {
        const data = readForm(event);
        const body = {
          name: field(data, 'name'),
          active: data.has('active'),
          tags: readTags(field(data, 'tags')),
        };
        submit(() =>
          item ? productionPut(`${kind}/${item.id}`, body) : productionPost(kind, body),
        );
      }}
    >
      <label>
        Name
        <input name="name" required maxLength={120} defaultValue={item?.name ?? ''} />
      </label>
      {kind === 'printers' && (
        <label>
          Compatibility tags, separated by commas
          <input
            name="tags"
            defaultValue={
              item && 'compatibilityTags' in item ? item.compatibilityTags.join(', ') : ''
            }
          />
        </label>
      )}
      <label className="production-checkbox">
        <input name="active" type="checkbox" defaultChecked={item?.active ?? true} /> Active
      </label>
      <button className="primary-button">{item ? 'Save equipment' : 'Add equipment'}</button>
      {item && kind === 'printers' && <RemovePrinter printer={item} submit={submit} />}
    </form>
  );
}

/** Removing a printer needs the administrator's password. The server refuses while work is scheduled on it. */
function RemovePrinter({ printer, submit }: { printer: Equipment; submit: Submit }) {
  const [password, setPassword] = useState('');
  return (
    <details className="production-remove">
      <summary>Remove this printer</summary>
      <p>
        Removing {printer.name} takes it off the calendar for good. It cannot be removed while it
        has scheduled or running jobs. Past jobs keep their history.
      </p>
      <label>
        Your password
        <input
          type="password"
          autoComplete="current-password"
          value={password}
          onChange={(event) => setPassword(event.target.value)}
          onKeyDown={(event) => {
            // Enter here must not submit the surrounding equipment form.
            if (event.key === 'Enter') event.preventDefault();
          }}
        />
      </label>
      <button
        type="button"
        className="danger-button"
        disabled={!password}
        onClick={() => submit(() => productionPost(`printers/${printer.id}/remove`, { password }))}
      >
        Remove printer
      </button>
    </details>
  );
}

function readTags(value: string) {
  return value
    .split(',')
    .map((part) => part.trim())
    .filter(Boolean);
}
