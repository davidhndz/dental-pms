import { describe, expect, it } from 'vitest';
import { columnOf, dropProblem, moveFor } from './kanban';
import type { BoardCase } from './production-api';

function card(over: Partial<BoardCase>): BoardCase {
  return {
    id: 'c1',
    requirementId: 'r1',
    requirementVersion: 'v1',
    inputReady: true,
    patientId: 'p1',
    patientName: 'Test Patient',
    appliance: 'Night guard',
    toothNumber: null,
    treatmentStatus: 'Accepted',
    stage: 'Scheduled',
    progress: 0,
    printer: 'Pro 2',
    plannedStart: null,
    readyAt: null,
    neededBy: null,
    fittingStart: null,
    fittingId: null,
    scanName: null,
    risk: null,
    attention: null,
    jobId: 'j1',
    jobVersion: 'v1',
    attempt: 1,
    problem: null,
    tag: null,
    next: {
      action: 'start-setup',
      label: 'Start setup',
      staffId: null,
      staffName: null,
      when: null,
      ready: true,
    },
    steps: [],
    ...over,
  } as BoardCase;
}

describe('kanban moves', () => {
  it('places cases by design status first, then by stage', () => {
    expect(columnOf(card({ design: 'Designing' }))).toBe('design');
    expect(columnOf(card({ design: 'Review' }))).toBe('approve');
    expect(columnOf(card({ design: 'Approved' }))).toBe('scheduled');
    expect(columnOf(card({ stage: 'Finishing' }))).toBe('finishing');
    expect(columnOf(card({ stage: 'Failed' }))).toBe('failed');
  });

  it('allows a drop only on the column the next step leads to', () => {
    const scheduled = card({});
    expect(dropProblem(scheduled, 'printing')).toBeNull();
    expect(dropProblem(scheduled, 'ready')).toMatch(/does not lead/);
    expect(dropProblem(scheduled, 'scheduled')).toMatch(/does not lead/);
  });

  it('turns the clearing step into a move to wash and cure', () => {
    const printing = card({
      stage: 'Printing',
      next: {
        action: 'release',
        label: 'Printer cleared',
        staffId: null,
        staffName: null,
        when: null,
        ready: true,
      },
    });
    expect(moveFor(printing)).toMatchObject({ kind: 'job', to: 'finishing' });
    expect(dropProblem(printing, 'finishing')).toBeNull();
  });

  it('offers no move while the step is waiting on something', () => {
    const waiting = card({
      stage: 'Scheduled',
      next: {
        action: 'start-setup',
        label: 'Start setup',
        staffId: null,
        staffName: null,
        when: null,
        ready: false,
        waitingOn: 'Practice Administrator is booked for something else until 9:25 AM.',
      },
    });
    expect(moveFor(waiting)).toMatchObject({
      kind: 'wait',
      reason: expect.stringMatching(/booked/),
    });
    expect(dropProblem(waiting, 'printing')).toMatch(/booked/);
  });

  it('holds a case in design until the clinician approves it', () => {
    expect(dropProblem(card({ design: 'Designing' }), 'order')).toMatch(/design tool/);
    const review = card({ design: 'Review', stage: 'Waiting', next: null });
    expect(moveFor(review)).toMatchObject({ kind: 'design', to: 'order' });
    expect(dropProblem(review, 'order')).toBeNull();
  });
});
