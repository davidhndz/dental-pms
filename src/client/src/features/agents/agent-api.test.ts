import { describe, expect, it } from 'vitest';
import { defaultOption, previewReply, proposalSchema, writerLabel } from './agent-api';

const proposal = proposalSchema.parse({
  id: 'p1',
  kind: 'ScheduleChange',
  status: 'Open',
  patientId: 'pt1',
  patientName: 'Elena Petrov',
  title: 'Elena Petrov asked to reschedule',
  reason: 'Two openings match.',
  quote: 'Can I come Thursday afternoon instead?',
  options: [
    {
      key: 'a',
      label: 'Move to Thu Dec 24 at 2:00 PM',
      detail: null,
      steps: [
        {
          kind: 'move',
          summary: 'Move the visit',
          appointmentId: 'v1',
          start: '2026-12-24T22:00:00Z',
        },
      ],
      reply: 'Hi {first_name}, moved to Thu Dec 24 at 2:00 PM.',
      when: 'Thu Dec 24 at 2:00 PM',
      recommended: false,
    },
    {
      key: 'b',
      label: 'Move to Thu Dec 24 at 3:00 PM',
      detail: null,
      steps: [{ kind: 'move', summary: 'Move the visit' }],
      reply: null,
      when: null,
      recommended: true,
    },
  ],
  writtenBy: 'rules',
  createdAt: '2026-12-19T16:00:00Z',
  expiresAt: '2026-12-19T18:00:00Z',
  chosenOption: null,
  decidedBy: null,
  decidedAt: null,
  outcome: null,
  version: 'v',
});

describe('agent proposals', () => {
  it('preselects the recommended option', () => {
    expect(defaultOption(proposal)?.key).toBe('b');
  });

  it('shows the first name in the reply preview', () => {
    expect(previewReply(proposal.options[0]!.reply!, proposal.patientName)).toBe(
      'Hi Elena, moved to Thu Dec 24 at 2:00 PM.',
    );
  });

  it('names who drafted it', () => {
    expect(writerLabel('rules')).toBe('Suggested by the rules');
    expect(writerLabel('anthropic:claude-sonnet-5-5')).toBe('Suggested by Claude');
  });
});
