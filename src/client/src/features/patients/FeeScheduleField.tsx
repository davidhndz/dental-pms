import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '../../lib/http';
import { assignFeeSchedule, feeSchedulesKey, loadFeeSchedules } from '../practice/practice-api';
import type { Patient } from './patient-api';

/** Which fee schedule the patient is quoted from. Front desk and administrators can change it. */
export function FeeScheduleField({ patient, editable }: { patient: Patient; editable: boolean }) {
  const queryClient = useQueryClient();
  const schedules = useQuery({
    queryKey: feeSchedulesKey,
    queryFn: ({ signal }) => loadFeeSchedules(signal),
  });
  const assign = useMutation({
    mutationFn: (id: string | null) => assignFeeSchedule(patient.id, id),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: ['patient', patient.id] }),
        queryClient.invalidateQueries({ queryKey: ['treatment-catalog'] }),
      ]),
  });
  const current = patient.feeScheduleId ?? null;
  const name = schedules.data?.find((item) => item.id === current)?.name;

  return (
    <div className="field fee-schedule-field">
      <label htmlFor="patient-fee-schedule">Fee schedule</label>
      {editable ? (
        <select
          id="patient-fee-schedule"
          value={current ?? ''}
          disabled={assign.isPending || !schedules.data}
          onChange={(event) => assign.mutate(event.target.value || null)}
        >
          <option value="">Insurance plan's fees, or office fees</option>
          {schedules.data
            ?.filter((item) => item.active || item.id === current)
            .map((item) => (
              <option key={item.id} value={item.id}>
                {item.name}
              </option>
            ))}
        </select>
      ) : (
        <p id="patient-fee-schedule">
          {current ? (name ?? '…') : "Insurance plan's fees, or office fees"}
        </p>
      )}
      {assign.isError && (
        <p className="error" role="alert">
          {assign.error instanceof ApiError
            ? assign.error.message
            : 'Unable to change the fee schedule.'}
        </p>
      )}
    </div>
  );
}
