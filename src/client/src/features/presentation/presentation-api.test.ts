import { describe, expect, it } from 'vitest';
import { defaultKind, usd, type CaseOption } from './presentation-api';

function option(kind: CaseOption['kind'], available: boolean): CaseOption {
  return {
    kind,
    title: kind,
    description: '',
    available,
    readyAt: null,
    readyText: null,
    fittingStart: null,
    fittingText: null,
    estimate: null,
    payments: [],
    note: null,
    times: [],
  };
}

describe('presentation helpers', () => {
  it('starts on the first option that can actually be done', () => {
    expect(defaultKind([option('SameDay', true), option('Lab', true), option('Defer', true)])).toBe(
      'SameDay',
    );
    expect(
      defaultKind([option('SameDay', false), option('Lab', true), option('Defer', true)]),
    ).toBe('Lab');
    expect(defaultKind([option('SameDay', false), option('Defer', true)])).toBe('Defer');
  });

  it('formats dollars the way the estimate lines do', () => {
    expect(usd(575)).toBe('$575.00');
    expect(usd(1100.5)).toBe('$1,100.50');
  });
});
