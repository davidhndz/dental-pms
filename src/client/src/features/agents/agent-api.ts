import { z } from 'zod';
import { getJson, writeJson } from '../../lib/http';

const stepSchema = z.object({
  kind: z.enum(['move', 'cancel', 'reprint', 'note']),
  summary: z.string(),
  appointmentId: z.string().nullable().optional(),
  start: z.string().nullable().optional(),
});

const optionSchema = z.object({
  key: z.string(),
  label: z.string(),
  detail: z.string().nullable(),
  steps: z.array(stepSchema),
  reply: z.string().nullable(),
  when: z.string().nullable(),
  recommended: z.boolean(),
});
export type ProposalOption = z.infer<typeof optionSchema>;

export const proposalSchema = z.object({
  id: z.string(),
  kind: z.enum(['ProductionRecovery', 'ScheduleChange']),
  status: z.enum(['Open', 'Applied', 'Dismissed', 'Stale', 'Failed']),
  patientId: z.string(),
  patientName: z.string(),
  title: z.string(),
  reason: z.string(),
  quote: z.string().nullable(),
  options: z.array(optionSchema),
  writtenBy: z.string(),
  createdAt: z.string(),
  expiresAt: z.string(),
  chosenOption: z.string().nullable(),
  decidedBy: z.string().nullable(),
  decidedAt: z.string().nullable(),
  outcome: z.string().nullable(),
  version: z.string(),
});
export type Proposal = z.infer<typeof proposalSchema>;
export type ProposalKind = Proposal['kind'];

const summarySchema = z.object({
  open: z.number(),
  productionRecovery: z.number(),
  scheduleChange: z.number(),
});

export const agentKeys = {
  all: ['agent-proposals'] as const,
  list: (kind?: ProposalKind, patientId?: string) =>
    ['agent-proposals', 'list', kind ?? 'any', patientId ?? 'any'] as const,
  summary: ['agent-proposals', 'summary'] as const,
};

export function getOpenProposals(kind?: ProposalKind, patientId?: string, signal?: AbortSignal) {
  const query = new URLSearchParams({ status: 'Open' });
  if (kind) query.set('kind', kind);
  if (patientId) query.set('patientId', patientId);
  return getJson(
    `/agent/proposals?${query.toString()}`,
    z.object({ proposals: z.array(proposalSchema) }),
    signal,
  ).then((body) => body.proposals);
}

export const getProposalSummary = (signal?: AbortSignal) =>
  getJson('/agent/proposals/summary', summarySchema, signal);

export const applyProposal = (proposal: Proposal, option: string, reply: string | null) =>
  writeJson(
    `/agent/proposals/${proposal.id}/apply`,
    'POST',
    { version: proposal.version, option, reply },
    proposalSchema,
  );

export const dismissProposal = (proposal: Proposal) =>
  writeJson(
    `/agent/proposals/${proposal.id}/dismiss`,
    'POST',
    { version: proposal.version, reason: null },
    proposalSchema,
  );

/** Who drafted it, in words: Claude when a model wrote it, otherwise the practice's rules. */
export function writerLabel(writtenBy: string): string {
  return writtenBy.startsWith('anthropic:') ? 'Suggested by Claude' : 'Suggested by the rules';
}

/** The option to preselect: the recommended one, else the first. */
export function defaultOption(proposal: Proposal): ProposalOption | undefined {
  return proposal.options.find((option) => option.recommended) ?? proposal.options[0];
}

/** Replies use {first_name}; staff see the patient's name in its place. */
export function previewReply(reply: string, patientName: string): string {
  return reply.replaceAll('{first_name}', patientName.split(' ')[0] ?? patientName);
}
