import { describe, expect, it } from 'vitest';
import { mergeDraft } from './visit-note-api';

const empty = { subjective: '', objective: '', assessment: '', plan: '' };

describe('mergeDraft', () => {
  it('fills empty sections, keeps typed text, and does not add the same draft twice', () => {
    const draft = { ...empty, subjective: 'Exam with Dr. Hart.', plan: 'Next visit: Hygiene.' };
    const typed = { ...empty, subjective: 'Sensitive to cold on the lower left.' };
    const once = mergeDraft(typed, draft);
    expect(once.subjective).toBe('Sensitive to cold on the lower left.\nExam with Dr. Hart.');
    expect(once.plan).toBe('Next visit: Hygiene.');
    expect(once.objective).toBe('');
    expect(mergeDraft(once, draft)).toEqual(once);
  });
});
