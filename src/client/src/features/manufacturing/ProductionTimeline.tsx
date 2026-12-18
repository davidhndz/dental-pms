import { useQuery } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { useState } from 'react';
import { Link } from 'react-router';
import { displayAppointmentDate } from '../scheduling/schedule-time';
import { loadTimeline, productionKey } from './production-api';

export function ProductionTimeline({
  zone,
  openRequirement,
}: {
  zone: string;
  openRequirement: (id: string) => void;
}) {
  const [day, setDay] = useState(() => DateTime.now().setZone(zone).toISODate() ?? '');
  const start = DateTime.fromISO(day, { zone }).startOf('day');
  const end = start.plus({ days: 1 });
  const from = start.toUTC().toISO() ?? '';
  const to = end.toUTC().toISO() ?? '';
  const query = useQuery({
    queryKey: [...productionKey, 'timeline', from, to],
    queryFn: ({ signal }) => loadTimeline(from, to, signal),
    enabled: !!from && !!to,
    refetchInterval: 30_000,
  });
  // Show the working day rather than 24 hours: 08:00–18:00, widened to include any commitment outside it.
  const blockHours = (query.data?.blocks ?? []).flatMap((block) => [
    DateTime.fromISO(block.start).diff(start, 'hours').hours,
    DateTime.fromISO(block.end).diff(start, 'hours').hours,
  ]);
  const firstHour = Math.max(0, Math.min(8, Math.floor(Math.min(...blockHours, 8))));
  const lastHour = Math.min(24, Math.max(18, Math.ceil(Math.max(...blockHours, 18))));
  const rangeStart = start.plus({ hours: firstHour });
  const hours = lastHour - firstHour;
  const columns = hours * 4;
  const position = (instant: string) =>
    DateTime.fromISO(instant).diff(rangeStart, 'minutes').minutes;
  const idleStaff = (query.data?.resources ?? [])
    .filter(
      (resource) =>
        resource.kind === 'Staff' &&
        !query.data?.blocks.some((block) => block.resourceId === resource.resourceId),
    )
    .map((resource) => resource.name);
  const clockTime = (instant: string) => DateTime.fromISO(instant).setZone(zone).toFormat('HH:mm');
  const formatted = (instant: string | null) =>
    instant ? displayAppointmentDate(instant, zone) : 'Pending';

  return (
    <section aria-label="Production timeline">
      <div className="timeline-toolbar">
        <label>
          Timeline date{' '}
          <input
            type="date"
            value={day}
            onChange={(event) => setDay(event.target.value)}
            required
          />
        </label>
        <button
          type="button"
          className="secondary-button"
          onClick={() => setDay(DateTime.now().setZone(zone).toISODate() ?? '')}
        >
          Today
        </button>
      </div>
      {query.isPending && from && <p role="status">Loading timeline…</p>}
      {query.isError && <p role="alert">Unable to load the production timeline.</p>}
      {query.data && (
        <>
          <div
            className="production-timeline"
            tabIndex={0}
            aria-label="Resource commitments by time"
          >
            {(['Printer', 'Staff', 'Station'] as const).map((kind) => (
              <section key={kind}>
                <h3>{kind === 'Staff' ? 'Staff' : `${kind}s`}</h3>
                <div
                  className="production-timeline-axis"
                  style={{ gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))` }}
                  aria-hidden="true"
                >
                  {Array.from({ length: hours }, (_, index) => (
                    <span key={index} style={{ gridColumn: `${index * 4 + 1} / span 4` }}>
                      {rangeStart.plus({ hours: index }).toFormat('HH:mm')}
                    </span>
                  ))}
                </div>
                {query.data.resources
                  .filter(
                    (resource) =>
                      resource.kind !== 'Staff' ||
                      query.data.blocks.some((block) => block.resourceId === resource.resourceId),
                  )
                  .filter((resource) => resource.kind === kind)
                  .map((resource) => {
                    const blocks = query.data.blocks
                      .filter((block) => block.resourceId === resource.resourceId)
                      .sort((a, b) => a.start.localeCompare(b.start));
                    return (
                      <div className="production-timeline-resource" key={resource.resourceId}>
                        <strong>{resource.name}</strong>
                        <div
                          className="production-timeline-grid"
                          style={{ gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))` }}
                        >
                          {blocks.map((block, index) => {
                            const left = Math.max(0, Math.floor(position(block.start) / 15));
                            const right = Math.min(
                              columns,
                              Math.max(left + 1, Math.ceil(position(block.end) / 15)),
                            );
                            const label = `${block.kind} · ${clockTime(block.start)}–${clockTime(block.end)}`;
                            return (
                              <span
                                key={index}
                                className={`production-timeline-block ${block.kind.startsWith('Actual') ? 'actual' : ''}`}
                                style={{ gridColumn: `${left + 1} / ${right + 1}` }}
                                title={`${block.label} · ${label}`}
                                aria-label={label}
                              >
                                {block.kind}
                              </span>
                            );
                          })}
                        </div>
                        <ul className="production-timeline-times">
                          {blocks.map((block, index) => (
                            <li key={index}>
                              {block.kind} {clockTime(block.start)}–{clockTime(block.end)}
                              {block.jobId ? ` · ${block.label}` : ''}
                            </li>
                          ))}
                        </ul>
                        {blocks.length === 0 && <small>No commitments</small>}
                      </div>
                    );
                  })}
                {kind === 'Staff' && idleStaff.length > 0 && (
                  <p className="muted">No commitments today: {idleStaff.join(', ')}.</p>
                )}
              </section>
            ))}
          </div>
          <section aria-label="Production alerts">
            <h2>Production alerts</h2>
            {query.data.alerts.length === 0 && <p>No blocked or late attempts.</p>}
            <ul className="record-list">
              {query.data.alerts.map((alert) => (
                <li key={alert.id}>
                  <button
                    type="button"
                    className="text-button"
                    onClick={() => openRequirement(alert.fabricationRequirementId)}
                  >
                    Attempt {alert.attemptNumber}
                  </button>{' '}
                  {alert.reason}
                </li>
              ))}
            </ul>
          </section>
          <section aria-label="Delivery deadlines">
            <h2>Delivery deadlines</h2>
            {query.data.milestones.length === 0 && <p>No fabrication requirements.</p>}
            <ul className="record-list">
              {query.data.milestones.map((item) => (
                <li key={item.requirementId}>
                  <div>
                    <button
                      type="button"
                      className="text-button"
                      onClick={() => openRequirement(item.requirementId)}
                    >
                      {item.procedureName}
                    </button>
                  </div>
                  <div>
                    Deadline {formatted(item.deadline)} · Predicted ready{' '}
                    {formatted(item.predictedReady)} · Actual ready {formatted(item.actualReady)}
                  </div>
                  {item.visitStart && (
                    <Link to={`/patients/${item.patientId}`}>
                      Delivery visit {formatted(item.visitStart)}
                    </Link>
                  )}
                  {item.risk && <p className="error">{item.risk}</p>}
                </li>
              ))}
            </ul>
          </section>
        </>
      )}
    </section>
  );
}
