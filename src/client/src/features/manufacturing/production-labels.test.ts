import { DateTime } from 'luxon';
import { describe, expect, it } from 'vitest';
import { stageLabel, whenLabel } from './production-labels';

describe('production labels', () => {
  const now = DateTime.fromISO('2026-12-17T15:00:00', { zone: 'America/Los_Angeles' });

  it('names the day relative to today in the practice timezone', () => {
    expect(whenLabel('2026-12-17T22:10:00Z', 'America/Los_Angeles', now)).toBe('Today 2:10 PM');
    expect(whenLabel('2026-12-18T17:30:00Z', 'America/Los_Angeles', now)).toBe('Tomorrow 9:30 AM');
    expect(whenLabel('2026-12-16T17:30:00Z', 'America/Los_Angeles', now)).toBe('Yesterday 9:30 AM');
    expect(whenLabel('2026-12-21T17:30:00Z', 'America/Los_Angeles', now)).toBe(
      'Mon, Dec 21 9:30 AM',
    );
  });

  it('uses office words for every stage', () => {
    expect(Object.values(stageLabel).every((label) => /^[A-Z][a-z]/.test(label))).toBe(true);
    expect(stageLabel.Finishing).toBe('Wash and cure');
  });
});
