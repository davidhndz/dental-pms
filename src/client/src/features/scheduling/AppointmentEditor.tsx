import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { useEffect, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { ApiError } from '../../lib/http';
import { getPatient, searchPatients } from '../patients/patient-api';
import { invalidateTreatment, schedulingChoices, treatmentKeys } from '../treatments/treatment-api';
import {
  getNextAvailable,
  saveAppointment,
  type Appointment,
  type ScheduleOptions,
  type SlotSearch,
  type SuggestedSlot,
} from './schedule-api';
import { dateTimeInput, displayAppointmentDate, displayTime, resolveStart } from './schedule-time';

type FormValues = {
  providerId: string;
  operatoryId: string;
  appointmentTypeId: string;
  localStart: string;
  durationMinutes: number;
  examProviderId: string;
  examOffsetMinutes: number;
  examMinutes: number;
};
/** What the calendar draws for an appointment that is not booked yet. */
export type DraftAppointment = {
  localStart: string;
  slotInstant?: string;
  durationMinutes: number;
  providerId: string;
  operatoryId: string;
  appointmentTypeName: string;
  patientName: string;
};
/** A new time picked on the calendar while the editor is already open. `nonce` makes repeat clicks distinct. */
export type SlotRequest = {
  nonce: number;
  start: string;
  slotInstant?: string;
  providerId?: string;
  operatoryId?: string;
  durationMinutes?: number;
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
  appointmentTypeId?: string;
};

export function AppointmentEditor({
  input,
  options,
  close,
  saved,
  slotRequest,
  onDraft,
}: {
  input: AppointmentEditorInput;
  options: ScheduleOptions;
  close: () => void;
  saved: (appointment: Appointment) => void;
  slotRequest?: SlotRequest;
  onDraft?: (draft: DraftAppointment | null) => void;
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
  const { register, handleSubmit, setValue, getValues, control } = useForm<FormValues>({
    defaultValues: {
      providerId: previous?.providerId ?? input.providerId ?? '',
      operatoryId: previous?.operatoryId ?? input.operatoryId ?? '',
      appointmentTypeId: previous?.appointmentTypeId ?? input.appointmentTypeId ?? '',
      localStart: previous ? dateTimeInput(previous.scheduledStart, options.timezone) : input.start,
      durationMinutes: previous
        ? (Date.parse(previous.scheduledEnd) - Date.parse(previous.scheduledStart)) / 60_000
        : (input.treatmentMinutes ?? 30),
      examProviderId: previous?.exam?.providerId ?? '',
      examOffsetMinutes: previous?.exam
        ? (Date.parse(previous.exam.start) - Date.parse(previous.scheduledStart)) / 60_000
        : 30,
      examMinutes: previous?.exam
        ? (Date.parse(previous.exam.end) - Date.parse(previous.exam.start)) / 60_000
        : 10,
    },
  });
  // New bookings start as a short confirm card. Only what is still missing is asked; the rest sits behind More options.
  const [expanded, setExpanded] = useState(!!previous);
  const [missing] = useState(() => {
    const values = getValues();
    return {
      provider: !values.providerId,
      operatory: !values.operatoryId,
      type: !values.appointmentTypeId,
    };
  });
  const watchedExam = useWatch({ control, name: 'examProviderId' });
  const [pickedInstant, setPickedInstant] = useState<string>();
  const [search, setSearch] = useState<SlotSearch | null>(null);
  const [watchedProvider, watchedOperatory, watchedType, watchedDuration, watchedStart] = useWatch({
    control,
    name: ['providerId', 'operatoryId', 'appointmentTypeId', 'durationMinutes', 'localStart'],
  });

  // A click on the calendar moves the draft without losing the chosen patient or anything else typed here.
  useEffect(() => {
    if (!slotRequest) return;
    setValue('localStart', slotRequest.start);
    if (slotRequest.providerId) setValue('providerId', slotRequest.providerId);
    if (slotRequest.operatoryId) setValue('operatoryId', slotRequest.operatoryId);
    if (slotRequest.durationMinutes) setValue('durationMinutes', slotRequest.durationMinutes);
  }, [slotRequest, setValue]);
  const [appliedRequest, setAppliedRequest] = useState(0);
  if (slotRequest && slotRequest.nonce !== appliedRequest) {
    setAppliedRequest(slotRequest.nonce);
    setPickedInstant(slotRequest.slotInstant);
    setValidation('');
  }

  // Report the appointment as it would look, so the calendar can show it before anything is saved.
  const patientName = selection?.name ?? '';
  const typeName = options.appointmentTypes.find((item) => item.id === watchedType)?.name ?? '';
  const draftInstant = pickedInstant ?? input.slotInstant;
  useEffect(() => {
    if (previous || !onDraft) return;
    onDraft({
      localStart: watchedStart,
      slotInstant: draftInstant,
      durationMinutes: Number(watchedDuration),
      providerId: watchedProvider,
      operatoryId: watchedOperatory,
      appointmentTypeName: typeName,
      patientName,
    });
  }, [
    previous,
    onDraft,
    watchedStart,
    draftInstant,
    watchedDuration,
    watchedProvider,
    watchedOperatory,
    typeName,
    patientName,
  ]);
  useEffect(() => () => onDraft?.(null), [onDraft]);
  const searchStale =
    !!search &&
    (search.patientId !== selection?.id ||
      search.providerId !== watchedProvider ||
      search.operatoryId !== watchedOperatory ||
      search.appointmentTypeId !== watchedType ||
      Number(search.durationMinutes) !== Number(watchedDuration));
  const suggestions = useQuery({
    queryKey: ['next-available', search],
    queryFn: ({ signal }) => getNextAvailable(search as SlotSearch, signal),
    enabled: !!search,
  });

  function findTimes() {
    const values = getValues();
    if (!selection || !values.appointmentTypeId || !(values.durationMinutes >= 1)) {
      setValidation('Select a patient and appointment type to find available times.');
      return;
    }

    setValidation('');
    setSearch({
      patientId: selection.id,
      appointmentTypeId: values.appointmentTypeId,
      durationMinutes: values.durationMinutes,
      providerId: values.providerId,
      operatoryId: values.operatoryId,
    });
  }

  function applySuggestion(slot: SuggestedSlot) {
    setValue('providerId', slot.providerId);
    setValue('operatoryId', slot.operatoryId);
    setValue('localStart', dateTimeInput(slot.start, options.timezone));
    setPickedInstant(slot.start);
    setValidation('');
  }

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
      previous?.scheduledStart ?? pickedInstant ?? input.slotInstant,
    );
    if (!scheduledStart) {
      setValidation(
        'Choose an unambiguous time in the practice timezone, or select the slot on the calendar.',
      );
      return;
    }

    setValidation('');
    const { providerId, operatoryId, appointmentTypeId, durationMinutes } = values;
    const exam = values.examProviderId
      ? {
          examProviderId: values.examProviderId,
          examOffsetMinutes: Number(values.examOffsetMinutes),
          examMinutes: Number(values.examMinutes),
        }
      : {};
    mutation.mutate({
      patientId,
      providerId,
      operatoryId,
      appointmentTypeId,
      durationMinutes,
      treatmentItemIds: treatmentIds,
      scheduledStart,
      ...exam,
    });
  }

  const start = DateTime.fromISO(watchedStart ?? '', { zone: options.timezone });
  const summaryWhen = start.isValid
    ? start.toFormat('ccc LLL d, h:mm a')
    : 'Pick a time on the calendar';
  const providerName = options.providers.find((item) => item.id === watchedProvider)?.name ?? '';
  const operatoryName =
    options.operatories.find((item) => item.id === watchedOperatory)?.name ?? '';
  const linkedNames = treatments
    .filter((item) => treatmentIds.includes(item.id))
    .map((item) => item.procedureName)
    .join(', ');

  return (
    <section className="surface form-surface scheduling-editor">
      <div className="section-heading">
        <h2>
          {previous ? 'Reschedule appointment' : expanded ? 'Book appointment' : 'Confirm visit'}
        </h2>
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
      {!previous && (
        <p className="muted schedule-draft-note">
          {expanded
            ? 'Click the calendar to try a time. The dashed block is a draft; nothing is booked until you confirm.'
            : 'Click the calendar to pick another time. Nothing is booked until you confirm.'}
        </p>
      )}
      {!expanded && (
        <div className="booking-summary" aria-label="Visit summary">
          <strong>{summaryWhen}</strong>
          <span>
            {[providerName, operatoryName, `${Number(watchedDuration) || 0} min`]
              .filter(Boolean)
              .join(' · ')}
          </span>
          {typeName && <span>{typeName}</span>}
          {linkedNames && <span className="muted">With {linkedNames}</span>}
        </div>
      )}
      <form className="workspace-form" onSubmit={handleSubmit(submit)}>
        <div className="form-grid">
          {(expanded || missing.provider) && (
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
          )}
          {(expanded || missing.operatory) && (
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
          )}
          {(expanded || missing.type) && (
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
                    if (type && !treatmentIds.length) {
                      setValue('durationMinutes', type.defaultDurationMinutes);
                    }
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
          )}
          {expanded && (
            <>
              <div className="field">
                <label htmlFor="schedule-start">Start time</label>
                <input
                  id="schedule-start"
                  type="datetime-local"
                  required
                  {...register('localStart')}
                />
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
            </>
          )}
        </div>
        {expanded && (
          <fieldset className="schedule-fields exam-fields">
            <legend>Doctor exam (optional)</legend>
            <div className="form-grid">
              <div className="field">
                <label htmlFor="schedule-exam-provider">Examining doctor</label>
                <select id="schedule-exam-provider" {...register('examProviderId')}>
                  <option value="">No exam</option>
                  {options.providers
                    .filter((item) => item.id !== watchedProvider)
                    .map((item) => (
                      <option key={item.id} value={item.id}>
                        {item.name}
                      </option>
                    ))}
                </select>
              </div>
              {watchedExam && (
                <>
                  <div className="field">
                    <label htmlFor="schedule-exam-offset">Minutes into the visit</label>
                    <input
                      id="schedule-exam-offset"
                      type="number"
                      min={0}
                      max={1440}
                      {...register('examOffsetMinutes', { valueAsNumber: true })}
                    />
                  </div>
                  <div className="field">
                    <label htmlFor="schedule-exam-minutes">Exam length (minutes)</label>
                    <input
                      id="schedule-exam-minutes"
                      type="number"
                      min={5}
                      max={60}
                      {...register('examMinutes', { valueAsNumber: true })}
                    />
                  </div>
                </>
              )}
            </div>
            <p className="muted">
              The doctor is held only for the exam minutes, so they stay free for the rest of the
              visit.
            </p>
          </fieldset>
        )}
        {expanded && !previous && selection && (
          <fieldset className="schedule-fields">
            <legend>Next available</legend>
            <p className="muted">
              Uses the selected provider and operatory, or any if left blank, and the duration
              above.
            </p>
            <button className="secondary-button" type="button" onClick={findTimes}>
              Find next available
            </button>
            {searchStale && (
              <p className="muted" role="status">
                Choices changed. Search again for current times.
              </p>
            )}
            {!searchStale && search && suggestions.isPending && <p role="status">Searching…</p>}
            {!searchStale && suggestions.isError && (
              <p className="error" role="alert">
                Unable to search for available times.
              </p>
            )}
            {!searchStale && suggestions.data?.length === 0 && (
              <p className="muted">No openings in the next 28 days for these choices.</p>
            )}
            {!searchStale && !!suggestions.data?.length && (
              <ul className="record-list">
                {suggestions.data.map((slot) => (
                  <li key={`${slot.start}-${slot.providerId}-${slot.operatoryId}`}>
                    <button
                      type="button"
                      className="text-button"
                      onClick={() => applySuggestion(slot)}
                    >
                      {displayAppointmentDate(slot.start, options.timezone)} –{' '}
                      {displayTime(slot.end, options.timezone)}
                    </button>
                    <span className="record-reference">
                      {slot.providerName} · {slot.operatoryName}
                    </span>
                  </li>
                ))}
              </ul>
            )}
          </fieldset>
        )}
        {expanded && selection && (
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
            {mutation.isPending
              ? 'Saving…'
              : previous
                ? 'Save reschedule'
                : expanded
                  ? 'Confirm appointment'
                  : 'Book it'}
          </button>
          {!expanded && (
            <button className="secondary-button" type="button" onClick={() => setExpanded(true)}>
              More options
            </button>
          )}
        </div>
      </form>
    </section>
  );
}

export function PatientPicker({
  onPick,
  id = 'schedule-patient-search',
}: {
  onPick: (patient: { id: string; name: string }) => void;
  id?: string;
}) {
  const [input, setInput] = useState('');
  const [search, setSearch] = useState('');
  useEffect(() => {
    const timer = window.setTimeout(() => setSearch(input.trim()), 250);
    return () => window.clearTimeout(timer);
  }, [input]);
  const patients = useQuery({
    queryKey: ['patients', 'booking', search],
    queryFn: ({ signal }) => searchPatients(search, false, 1, signal),
    enabled: search.length >= 2,
  });

  return (
    <div className="patient-lookup">
      <label htmlFor={id}>Find a patient</label>
      <input
        id={id}
        type="search"
        value={input}
        maxLength={100}
        autoComplete="off"
        onChange={(event) => setInput(event.target.value)}
        placeholder="Type a name or patient ID"
      />
      {search.length >= 2 && patients.isPending && <p role="status">Searching…</p>}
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
                type="button"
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
