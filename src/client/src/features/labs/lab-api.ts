import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';

export const labSchema = z.object({
  id: z.string(),
  name: z.string(),
  phone: z.string().nullable(),
  turnaroundDays: z.number(),
  active: z.boolean(),
  version: z.string(),
});
export type OutsideLab = z.infer<typeof labSchema>;

export const labCaseStatuses = ['ToSend', 'Sent', 'Received', 'Delivered', 'Cancelled'] as const;
export const labCaseSchema = z.object({
  id: z.string(),
  patientId: z.string(),
  patientName: z.string(),
  treatmentItemId: z.string().nullable(),
  labId: z.string(),
  labName: z.string(),
  labPhone: z.string().nullable(),
  description: z.string(),
  toothNumber: z.number().nullable(),
  status: z.enum(labCaseStatuses),
  sentAt: z.string().nullable(),
  dueBack: z.string(),
  receivedAt: z.string().nullable(),
  deliveredAt: z.string().nullable(),
  deliveryAppointmentId: z.string().nullable(),
  fittingStart: z.string().nullable(),
  notes: z.string().nullable(),
  risk: z.string().nullable(),
  next: z.string().nullable(),
  version: z.string(),
});
export type LabCase = z.infer<typeof labCaseSchema>;
export type LabAction = 'send' | 'receive' | 'deliver' | 'cancel';

export const labKeys = {
  labs: ['labs'] as const,
  cases: ['lab-cases'] as const,
};

export const statusLabels: Record<LabCase['status'], string> = {
  ToSend: 'To send',
  Sent: 'At the lab',
  Received: 'Back in office',
  Delivered: 'Delivered',
  Cancelled: 'Cancelled',
};

/** The one step that moves a case forward, plus cancel while it hasn't been fitted. */
export function actionsFor(status: LabCase['status']): { action: LabAction; label: string }[] {
  const forward: Partial<Record<LabCase['status'], { action: LabAction; label: string }>> = {
    ToSend: { action: 'send', label: 'Mark sent' },
    Sent: { action: 'receive', label: 'Mark received' },
    Received: { action: 'deliver', label: 'Mark delivered' },
  };
  const step = forward[status];
  if (!step) return [];
  return [step, { action: 'cancel', label: 'Cancel' }];
}

export const listLabs = (signal?: AbortSignal) => getJson('/labs', z.array(labSchema), signal);
export const saveLab = (
  lab: Omit<OutsideLab, 'id' | 'version'> & { id?: string; version?: string },
) =>
  writeJson(
    lab.id ? `/labs/${lab.id}` : '/labs',
    lab.id ? 'PUT' : 'POST',
    { ...lab, expectedVersion: lab.version },
    labSchema,
  );
export const listLabCases = (signal?: AbortSignal) =>
  getJson('/lab-cases', z.array(labCaseSchema), signal);
export const actOnLabCase = (item: LabCase, action: LabAction) =>
  writeJson(
    `/lab-cases/${item.id}/${action}`,
    'POST',
    { expectedVersion: item.version },
    labCaseSchema,
  );
