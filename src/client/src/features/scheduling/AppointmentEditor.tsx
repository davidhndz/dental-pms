import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { useForm } from 'react-hook-form';
import { ApiError } from '../../lib/http';
import { getPatient, searchPatients } from '../patients/patient-api';
import { invalidateTreatment, schedulingChoices, treatmentKeys } from '../treatments/treatment-api';
import { saveAppointment, type Appointment, type ScheduleOptions } from './schedule-api';
import { dateTimeInput, resolveStart } from './schedule-time';

type FormValues = {
  providerId: string;
  operatoryId: string;
  appointmentTypeId: string;
  localStart: string;
  durationMinutes: number;
};
export type AppointmentEditorInput = {
  previous?: Appointment;
  patientId?: string;
  start: string;
  slotInstant?: string;
  providerId?: string;
  operatoryId?: string;
  treatmentId?: string;
  treatmentMinutes?: number;
};

export function AppointmentEditor({
  input,
  options,
  close,
  saved,
}: {
  input: AppointmentEditorInput;
  options: ScheduleOptions;
  close: () => void;
  saved: (appointment: Appointment) => void;
}) {
  const previous = input.previous;
  const [treatmentIds, setTreatmentIds] = useState(() =>
    previous
      ? previous.treatments.filter((item) => item.active).map((item) => item.id)
      : input.treatmentId
        ? [input.treatmentId]
        : [],
  );
  const queryClient = useQueryClient();
  const [picked, setPicked] = useState<{ id: string; name: string } | null>(
    previous ? { id: previous.patientId, name: previous.patientName } : null,
  );
  const [usePreset, setUsePreset] = useState(!previous && !!input.patientId);
  const preset = useQuery({
    queryKey: ['patient', input.patientId],
    queryFn: ({ signal }) => getPatient(input.patientId ?? '', signal),
    enabled: usePreset,
  });
  const selection =
    picked ??
    (usePreset && preset.data?.active
      ? { id: preset.data.id, name: `${preset.data.firstName} ${preset.data.lastName}` }
      : null);
  const [validation, setValidation] = useState('');
  const choices = useQuery({
    queryKey: [...treatmentKeys.worklist, 'booking', selection?.id],
    queryFn: ({ signal }) => schedulingChoices(signal, selection?.id ?? ''),
    enabled: !!selection,
  });
  const linked =
    previous?.patientId === selection?.id
      ? (previous?.treatments.filter((item) => item.active) ?? [])
      : [];
  const treatments = [...linked, ...(choices.data ?? [])];
  const unavailableSelection =
    choices.isSuccess && treatmentIds.some((id) => !treatments.some((item) => item.id === id));
  const defaultType = options.appointmentTypes[0];
  const { register, handleSubmit, setValue } = useForm<FormValues>({
    defaultValues: {
      providerId: previous?.providerId ?? input.providerId ?? '',
      operatoryId: previous?.operatoryId ?? input.operatoryId ?? '',
      appointmentTypeId: previous?.appointmentTypeId ?? defaultType?.id ?? '',
      localStart: previous ? dateTimeInput(previous.scheduledStart, options.timezone) : input.start,
      durationMinutes: previous
        ? (Date.parse(previous.scheduledEnd) - Date.parse(previous.scheduledStart)) / 60_000
        : (input.treatmentMinutes ?? defaultType?.defaultDurationMinutes ?? 30),
    },
  });
  const mutation = useMutation({
    mutationFn: (values: Parameters<typeof saveAppointment>[0]) =>
      saveAppointment(values, previous),
    onSuccess: async (appointment) => {
      await invalidateTreatment(queryClient, appointment.patientId);
      if (previous && previous.patientId !== appointment.patientId) {
        await invalidateTreatment(queryClient, previous.patientId);
      }
      saved(appointment);
    },
  });

  function submit(values: FormValues) {
    const patientId = selection?.id;
    if (!patientId) {
      setValidation('Select a patient before saving.');
      return;
    }

    const scheduledStart = resolveStart(
      values.localStart,
      options.timezone,
      previous?.scheduledStart ?? input.slotInstant,
    );
    if (!scheduledStart) {
      setValidation(
        'Choose an unambiguous time in the practice timezone, or select the slot on the calendar.',
      );
      return;
    }

    setValidation('');
    const { providerId, operatoryId, appointmentTypeId, durationMinutes } = values;
    mutation.mutate({
      patientId,
      providerId,
      operatoryId,
      appointmentTypeId,
      durationMinutes,
      treatmentItemIds: treatmentIds,
      scheduledStart,
    });
  }

  return (
    <section className="surface form-surface scheduling-editor">
      <div className="section-heading">
        <h2>{previous ? 'Reschedule appointment' : 'Book appointment'}</h2>
        <button className="secondary-button" type="button" onClick={close}>
          Close
        </button>
      </div>
      <div className="schedule-patient">
        {selection ? (
          <div className="inline-actions">
            <strong>{selection.name}</strong>
            <button
              className="text-button"
              type="button"
              onClick={() => {
                setPicked(null);
                setUsePreset(false);
                setTreatmentIds([]);
              }}
            >
              Change patient
            </button>
          </div>
        ) : (
          <>
            {usePreset && preset.isPending && <p role="status">Loading patient…</p>}
            {usePreset && (preset.isError || (preset.data && !preset.data.active)) && (
              <p className="error" role="alert">
                This patient is unavailable for booking.
              </p>
            )}
            <PatientPicker
              onPick={(patient) => {
                setPicked(patient);
                setUsePreset(false);
                setValidation('');
              }}
            />
          </>
        )}
      </div>
      <form className="workspace-form" onSubmit={handleSubmit(submit)}>
        <div className="form-grid">
          <div className="field">
            <label htmlFor="schedule-provider">Provider</label>
            <select id="schedule-provider" required {...register('providerId')}>
              <option value="">Select provider</option>
              {options.providers.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.name}
                </option>
              ))}
            </select>
          </div>
          <div className="field">
            <label htmlFor="schedule-operatory">Operatory</label>
            <select id="schedule-operatory" required {...register('operatoryId')}>
              <option value="">Select operatory</option>
              {options.operatories.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.name}
                </option>
              ))}
            </select>
          </div>
          <div className="field">
            <label htmlFor="schedule-type">Appointment type</label>
            <select
              id="schedule-type"
              required
              {...register('appointmentTypeId', {
                onChange: (event) => {
                  const type = options.appointmentTypes.find(
                    (item) => item.id === event.target.value,
                  );
                  if (type) setValue('durationMinutes', type.defaultDurationMinutes);
                },
              })}
            >
              <option value="">Select appointment type</option>
              {options.appointmentTypes.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.name}
                </option>
              ))}
            </select>
          </div>
          <div className="field">
            <label htmlFor="schedule-start">Start time</label>
            <input id="schedule-start" type="datetime-local" required {...register('localStart')} />
            <span className="record-reference">{options.timezone}</span>
          </div>
          <div className="field">
            <label htmlFor="schedule-duration">Duration (minutes)</label>
            <input
              id="schedule-duration"
              type="number"
              min={1}
              max={1440}
              required
              {...register('durationMinutes', { valueAsNumber: true })}
            />
          </div>
        </div>
        {selection && (
          <fieldset className="schedule-fields">
            <legend>Accepted treatment</legend>
            {choices.isPending && <p role="status">Loading available treatment…</p>}
            {choices.isError && (
              <p className="error" role="alert">
                Unable to load accepted treatment.
              </p>
            )}
            {choices.isSuccess && !treatments.length && !unavailableSelection && (
              <p className="muted">No accepted treatment to link.</p>
            )}
            {treatments.map((item) => (
              <label className="checkbox" key={item.id}>
                <input
                  type="checkbox"
                  checked={treatmentIds.includes(item.id)}
                  onChange={(event) => {
                    setTreatmentIds((ids) =>
                      event.target.checked ? [...ids, item.id] : ids.filter((id) => id !== item.id),
                    );
                  }}
                />
                {item.procedureName} · {item.durationMinutes} min
              </label>
            ))}
            {unavailableSelection && (
              <div className="inline-actions">
                <p className="error" role="alert">
                  A selected treatment is no longer available for this booking.
                </p>
                <button
                  className="secondary-button"
                  type="button"
                  onClick={() =>
                    setTreatmentIds((ids) =>
                      ids.filter((id) => treatments.some((item) => item.id === id)),
                    )
                  }
                >
                  Remove unavailable selection
                </button>
              </div>
            )}
          </fieldset>
        )}
        {(validation || mutation.isError) && (
          <p className="error" role="alert">
            {validation ||
              (mutation.error instanceof ApiError
                ? mutation.error.message
                : 'Unable to save the appointment.')}
          </p>
        )}
        <div className="inline-actions">
          <button className="primary-button" disabled={mutation.isPending}>
            {mutation.isPending ? 'Saving…' : previous ? 'Save reschedule' : 'Save appointment'}
          </button>
        </div>
      </form>
    </section>
  );
}

function PatientPicker({ onPick }: { onPick: (patient: { id: string; name: string }) => void }) {
  const [input, setInput] = useState('');
  const [search, setSearch] = useState('');
  const patients = useQuery({
    queryKey: ['patients', 'booking', search],
    queryFn: ({ signal }) => searchPatients(search, false, 1, signal),
    enabled: !!search,
  });

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSearch(input.trim());
  }

  return (
    <div>
      <form className="workspace-form patient-lookup" onSubmit={submit}>
        <label htmlFor="schedule-patient-search">Find a patient</label>
        <div className="inline-actions">
          <input
            id="schedule-patient-search"
            type="search"
            value={input}
            maxLength={100}
            onChange={(event) => setInput(event.target.value)}
            placeholder="Patient name or ID"
          />
          <button className="secondary-button" disabled={!input.trim()}>
            Find patient
          </button>
        </div>
      </form>
      {search && patients.isPending && <p role="status">Searching…</p>}
      {patients.isError && (
        <p className="error" role="alert">
          Unable to search for patients.
        </p>
      )}
      {patients.data?.items.length === 0 && <p className="muted">No matching active patients.</p>}
      {!!patients.data?.items.length && (
        <ul className="record-list">
          {patients.data.items.map((item) => (
            <li key={item.id}>
              <button
                className="text-button"
                onClick={() => onPick({ id: item.id, name: `${item.firstName} ${item.lastName}` })}
              >
                {item.firstName} {item.lastName}{' '}
                <span className="muted">· {item.patientNumber}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
