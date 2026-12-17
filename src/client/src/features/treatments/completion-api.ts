import { z } from 'zod';
import { toothCondition, toothSurface, type ToothSurface } from '../clinical/chart-api';
import { getJson, writeJson } from '../../lib/http';

const performed = z.object({
  id: z.uuid(),
  procedureName: z.string(),
  toothNumber: z.number().nullable(),
  fee: z.string(),
  treatmentItemId: z.uuid().nullable(),
  completedAt: z.string(),
  chartFindingId: z.uuid().nullable(),
  chargeId: z.uuid().nullable(),
});
const choice = z.object({
  id: z.uuid(),
  procedureName: z.string(),
  toothNumber: z.number().nullable(),
  surfaces: z.array(toothSurface),
  findingId: z.uuid().nullable(),
  version: z.uuid(),
  quotedFee: z.string(),
});

export type CompletionChoice = z.infer<typeof choice>;
type ChartChange = {
  confirmed: boolean;
  condition?: z.infer<typeof toothCondition>;
  findingId?: string;
  note?: string;
};
export type CompletionForm =
  | { item: CompletionChoice; chartChange?: ChartChange }
  | {
      catalogId: string;
      toothNumber: number | null;
      surfaces: ToothSurface[];
      chartChange?: ChartChange;
    };

export function getCompletion(appointmentId: string, signal: AbortSignal) {
  return getJson(
    `/appointments/${appointmentId}/procedure-completion`,
    z.object({ choices: z.array(choice), completed: z.array(performed) }),
    signal,
  );
}

export function completeProcedure(appointmentId: string, input: CompletionForm, requestId: string) {
  if ('item' in input) {
    return writeJson(
      `/treatment-items/${input.item.id}/complete`,
      'POST',
      {
        appointmentId,
        requestId,
        expectedVersion: input.item.version,
        chartChange: input.chartChange,
      },
      performed,
    );
  }

  return writeJson(
    `/appointments/${appointmentId}/performed-procedures`,
    'POST',
    { ...input, requestId },
    performed,
  );
}
