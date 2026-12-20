import { describe, expect, it } from 'vitest';
import { actionsFor } from './lab-api';
import { splitItems, type AttentionItem } from '../reports/report-api';

describe('lab case actions', () => {
  it('offers the one next step and cancel until the case is fitted', () => {
    expect(actionsFor('ToSend').map((item) => item.action)).toEqual(['send', 'cancel']);
    expect(actionsFor('Sent').map((item) => item.action)).toEqual(['receive', 'cancel']);
    expect(actionsFor('Received').map((item) => item.action)).toEqual(['deliver', 'cancel']);
    expect(actionsFor('Delivered')).toEqual([]);
    expect(actionsFor('Cancelled')).toEqual([]);
  });
});

describe('close the day', () => {
  const item = (blocking: boolean): AttentionItem => ({
    kind: 'x',
    blocking,
    title: 't',
    detail: 'd',
    patientId: null,
    patientName: null,
    actionLabel: 'Open',
    actionLink: '/',
  });
  it('keeps blocking items for today and the rest for tomorrow', () => {
    const { today, later } = splitItems([item(true), item(false), item(true)]);
    expect(today).toHaveLength(2);
    expect(later).toHaveLength(1);
  });
});
