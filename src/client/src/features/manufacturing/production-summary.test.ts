import { DateTime } from 'luxon';
import { describe, expect, it } from 'vitest';
import type { BoardCase } from './production-api';
import { needsYou, nextStep, slack, statusWord, whenGroup } from './production-summary';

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

const zone = 'America/Los_Angeles';
const now = DateTime.fromISO('2027-03-10T10:00:00', { zone });
const at = (hours: number) => now.plus({ hours }).toUTC().toISO()!;

describe('slack', () => {
  it('is calm with time to spare, tight under two hours, late when ready after it is needed', () => {
    expect(slack(card({ readyAt: at(1), neededBy: at(5) }), now)).toBe('ok');
    expect(slack(card({ readyAt: at(1), neededBy: at(2) }), now)).toBe('tight');
    expect(slack(card({ readyAt: at(3), fittingStart: at(2) }), now)).toBe('late');
    expect(slack(card({ neededBy: at(-1) }), now)).toBe('late');
    expect(slack(card({ stage: 'Ready', neededBy: at(-1) }), now)).toBeNull();
  });
});

describe('whenGroup', () => {
  it('puts overdue work in today and sorts the rest by day', () => {
    expect(whenGroup(card({ neededBy: at(-30) }), zone, now)).toBe('today');
    expect(whenGroup(card({ neededBy: at(4) }), zone, now)).toBe('today');
    expect(whenGroup(card({ neededBy: at(24) }), zone, now)).toBe('tomorrow');
    expect(whenGroup(card({ neededBy: at(24 * 4) }), zone, now)).toBe('week');
    expect(whenGroup(card({ neededBy: at(24 * 9) }), zone, now)).toBe('later');
    expect(whenGroup(card({}), zone, now)).toBe('unscheduled');
    expect(whenGroup(card({ stage: 'Fitted' }), zone, now)).toBe('fitted');
  });
});

describe('statusWord and nextStep', () => {
  it('says a finished print needs unloading, and offers that step', () => {
    const done = card({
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
    expect(statusWord(done, zone, now)).toEqual({ text: 'Done · unload', tone: 'warning' });
    expect(nextStep(done)).toEqual({ kind: 'advance', label: 'Printer cleared' });
  });

  it('offers no button while the next step is waiting on someone', () => {
    const waiting = card({
      next: {
        action: 'start-setup',
        label: 'Start setup',
        staffId: null,
        staffName: null,
        when: null,
        ready: false,
      },
    });
    expect(nextStep(waiting)).toBeNull();
    expect(nextStep(card({ stage: 'Failed' }))).toEqual({ kind: 'reprint', label: 'Reprint' });
    expect(nextStep(card({ stage: 'Waiting', inputReady: false, next: null }))).toEqual({
      kind: 'confirmScan',
      label: 'Confirm scan',
    });
  });
});

describe('needsYou', () => {
  it('puts failures first, groups the same problem, and leaves calm work out', () => {
    const release = {
      action: 'release',
      label: 'Printer cleared',
      staffId: null,
      staffName: null,
      when: null,
      ready: true,
    };
    const rows = needsYou(
      [
        card({ id: 'a', stage: 'Printing', next: release, neededBy: at(2), readyAt: at(0) }),
        card({ id: 'b', stage: 'Printing', next: release, neededBy: at(6), readyAt: at(0) }),
        card({
          id: 'c',
          stage: 'Failed',
          printer: 'Midas A',
          patientName: 'Owen T',
          appliance: 'Crown',
          neededBy: at(5),
        }),
        card({ id: 'd', readyAt: at(1), neededBy: at(8) }),
      ],
      zone,
      now,
    );
    expect(rows.map((row) => row.key)).toEqual(['failed-c', 'unload']);
    expect(rows[0]).toMatchObject({ tone: 'danger', button: 'Reprint', step: 'reprint' });
    expect(rows[0].text).toBe('Crown for Owen T failed on Midas A · needed Today 3:00 PM');
    expect(rows[1]).toMatchObject({
      text: '2 printers are done · unload and clear',
      ids: ['a', 'b'],
      button: 'Show them',
    });
  });
});
