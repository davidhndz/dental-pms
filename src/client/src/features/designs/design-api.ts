import { z } from 'zod';
import { getJson, post, writeJson } from '../../lib/http';

export const designServices = ['AiStudio', 'SprintRayAi', 'SignatureDesign'] as const;
export type DesignServiceId = (typeof designServices)[number];

const revisionSchema = z.object({
  id: z.string(),
  number: z.number(),
  service: z.enum(designServices),
  serviceName: z.string(),
  instructions: z.string().nullable(),
  changeRequest: z.string().nullable(),
  status: z.enum(['Designing', 'Ready', 'Approved', 'ChangesRequested', 'Replaced']),
  orderedBy: z.string().nullable(),
  orderedAt: z.string(),
  readyAt: z.string().nullable(),
  summary: z.string().nullable(),
  fee: z.number(),
  decidedBy: z.string().nullable(),
  decidedAt: z.string().nullable(),
});
export type DesignRevision = z.infer<typeof revisionSchema>;

export const designCaseSchema = z.object({
  requirementId: z.string(),
  version: z.string(),
  design: z.string(),
  canOrder: z.boolean(),
  cannotOrderReason: z.string().nullable(),
  canDecide: z.boolean(),
  services: z.array(
    z.object({
      service: z.enum(designServices),
      name: z.string(),
      where: z.string(),
      minutes: z.number(),
      fee: z.number(),
      turnaround: z.string(),
    }),
  ),
  revisions: z.array(revisionSchema),
});
export type DesignCase = z.infer<typeof designCaseSchema>;

export const designKeys = { case: (requirementId: string) => ['designs', requirementId] as const };

export const getDesignCase = (requirementId: string, signal?: AbortSignal) =>
  getJson(`/requirements/${requirementId}/designs`, designCaseSchema, signal);

export const orderDesign = (current: DesignCase, service: DesignServiceId, instructions: string) =>
  writeJson(
    `/requirements/${current.requirementId}/designs`,
    'POST',
    { version: current.version, service, instructions: instructions.trim() || null },
    designCaseSchema,
  );

/** Approves, or sends back with a note, the revision the clinician is looking at. */
export const decideRevision = (
  current: DesignCase,
  revision: number,
  approve: boolean,
  changes?: string,
) =>
  post(`/production/requirements/${current.requirementId}/design`, {
    version: current.version,
    approve,
    revision,
    changes: changes?.trim() || null,
  });

export const revisionStatusText: Record<DesignRevision['status'], string> = {
  Designing: 'Being designed',
  Ready: 'Ready for review',
  Approved: 'Approved',
  ChangesRequested: 'Sent back for changes',
  Replaced: 'Replaced',
};
