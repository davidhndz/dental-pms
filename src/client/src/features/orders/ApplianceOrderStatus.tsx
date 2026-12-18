import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '../../lib/http';
import { productionKey } from '../manufacturing/production-api';
import { getScheduleOptions } from '../scheduling/schedule-api';
import { displayAppointmentDate } from '../scheduling/schedule-time';
import { invalidateTreatment } from '../treatments/treatment-api';
import { listOrders, reprintJob, type ApplianceOrder } from './order-api';

const steps = ['Planned', 'Printing', 'Finishing', 'Ready for fitting'];

/** Where each ordered appliance is, in the office's words, with one-click recovery from a failed print. */
export function ApplianceOrderStatus({ patientId }: { patientId: string }) {
  const queryClient = useQueryClient();
  const orders = useQuery({
    queryKey: ['appliance-orders', patientId],
    queryFn: ({ signal }) => listOrders(patientId, signal),
    refetchInterval: 30_000,
  });
  const options = useQuery({
    queryKey: ['schedule-options'],
    queryFn: ({ signal }) => getScheduleOptions(signal),
  });
  const reprint = useMutation({
    mutationFn: (order: ApplianceOrder) => reprintJob(order.jobId ?? '', order.jobVersion ?? ''),
    onSuccess: async () => {
      await Promise.all([
        invalidateTreatment(queryClient, patientId),
        queryClient.invalidateQueries({ queryKey: ['appliance-orders', patientId] }),
        queryClient.invalidateQueries({ queryKey: productionKey }),
      ]);
    },
  });
  const zone = options.data?.timezone ?? 'UTC';
  if (!orders.data?.length) return null;

  return (
    <section className="surface form-surface" aria-label="Appliance orders">
      <h2>Appliance orders</h2>
      <ul className="record-list">
        {orders.data.map((order) => (
          <li key={order.requirementId} className="order-status">
            <div className="section-heading">
              <strong>{order.procedureName}</strong>
              <span className={order.needsReprint ? 'status-inactive' : 'status-active'}>
                {order.stage}
              </span>
            </div>
            {!order.needsReprint && (
              <ol className="order-progress" aria-label="Progress">
                {steps.map((step, index) => (
                  <li
                    key={step}
                    className={steps.indexOf(order.stage) >= index ? 'reached' : undefined}
                  >
                    {step}
                  </li>
                ))}
              </ol>
            )}
            <p className="record-reference">
              {order.readyAt && `Ready ${displayAppointmentDate(order.readyAt, zone)}`}
              {order.fittingStart &&
                ` · Fitting ${displayAppointmentDate(order.fittingStart, zone)}`}
              {order.neededBy && ` · Needed by ${displayAppointmentDate(order.neededBy, zone)}`}
            </p>
            {order.needsReprint && (
              <div className="form-actions">
                <p className="error" role="status">
                  {order.problem ?? 'The last print did not finish.'}
                </p>
                <button
                  className="primary-button"
                  type="button"
                  disabled={reprint.isPending}
                  onClick={() => reprint.mutate(order)}
                >
                  Reprint
                </button>
              </div>
            )}
          </li>
        ))}
      </ul>
      {reprint.data && (
        <p role="status" className={reprint.data.scheduled ? undefined : 'error'}>
          {reprint.data.scheduled
            ? 'Reprint planned.'
            : `Reprint queued but not planned yet. ${reprint.data.reason ?? ''}`}
        </p>
      )}
      {reprint.isError && (
        <p className="error" role="alert">
          {reprint.error instanceof ApiError ? reprint.error.message : 'Unable to reprint.'}
        </p>
      )}
    </section>
  );
}
