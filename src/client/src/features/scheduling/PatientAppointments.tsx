import { useQuery } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { Link } from 'react-router';
import { getPatientAppointments, getScheduleOptions, type Appointment } from './schedule-api';
import { displayAppointmentDate, statusLabel } from './schedule-time';

export function usePatientAppointments(patientId: string) {
  return useQuery({
    queryKey: ['patient-appointments', patientId],
    queryFn: ({ signal }) => getPatientAppointments(patientId, signal),
  });
}

export function AppointmentLink({ item, timezone }: { item: Appointment; timezone: string }) {
  const date = DateTime.fromISO(item.scheduledStart, { zone: timezone }).toISODate();
  return (
    <Link className="text-button" to={`/schedule?date=${date ?? ''}`}>
      {displayAppointmentDate(item.scheduledStart, timezone)} · {item.appointmentTypeName}
    </Link>
  );
}

export function PatientAppointments({ patientId, active }: { patientId: string; active: boolean }) {
  const appointments = usePatientAppointments(patientId);
  const options = useQuery({
    queryKey: ['schedule-options'],
    queryFn: ({ signal }) => getScheduleOptions(signal),
  });

  return (
    <section className="surface form-surface">
      <div className="section-heading">
        <h2>Appointment history</h2>
        {active && (
          <Link className="secondary-button" to={`/schedule?patient=${patientId}`}>
            Book appointment
          </Link>
        )}
      </div>
      {(appointments.isPending || options.isPending) && <p role="status">Loading appointments…</p>}
      {(appointments.isError || options.isError) && (
        <p className="error" role="alert">
          Unable to load appointments.
        </p>
      )}
      {appointments.data &&
        options.data &&
        (appointments.data.recent.length ? (
          <ul className="record-list">
            {appointments.data.recent.map((item) => (
              <li key={item.id}>
                <AppointmentLink item={item} timezone={options.data.timezone} />
                <span className="muted">
                  {item.providerName} · {item.operatoryName} · {statusLabel[item.status]}
                </span>
              </li>
            ))}
          </ul>
        ) : (
          <p className="muted">No appointments for this patient.</p>
        ))}
    </section>
  );
}
