import { describe, expect, it } from 'vitest';
import { examFields, openingQuery, searchWindow, startParam } from './schedule-api';

const base = {
  patientId: 'p',
  appointmentTypeId: 't',
  durationMinutes: 30,
  providerId: '',
  operatoryId: '',
  days: 28,
};

describe('examFields', () => {
  it('keeps the doctor exam the same number of minutes into a moved visit', () => {
    const scheduledStart = '2027-02-02T18:00:00+00:00';
    const exam = {
      providerId: 'doctor',
      providerName: 'Dr. Hart',
      start: '2027-02-02T18:40:00+00:00',
      end: '2027-02-02T18:50:00+00:00',
    };
    expect(examFields({ scheduledStart, exam })).toEqual({
      examProviderId: 'doctor',
      examOffsetMinutes: 40,
      examMinutes: 10,
    });
    expect(examFields({ scheduledStart, exam: null })).toEqual({});
  });
});

describe('openingQuery', () => {
  it('sends only the chosen weekdays and the time window', () => {
    const query = openingQuery({ ...base, weekdays: [4, 2], timeFrom: '13:00', timeTo: '17:00' });
    expect(query.get('weekdays')).toBe('2,4');
    expect(query.get('timeFrom')).toBe('13:00');
    expect(query.get('timeTo')).toBe('17:00');
    expect(query.get('days')).toBe('28');
    expect(query.get('perDay')).toBe('3');
    expect(query.has('providerId')).toBe(false);
  });

  it('leaves weekdays out when every day is chosen and caps the range at 60 days', () => {
    const query = openingQuery({ ...base, weekdays: [0, 1, 2, 3, 4, 5, 6], days: 84 });
    expect(query.has('weekdays')).toBe(false);
    expect(query.get('days')).toBe('60');
  });

  it('lists every opening of one chosen day', () => {
    const query = openingQuery({ ...base, weekdays: [], days: 1, perDay: null });
    expect(query.has('perDay')).toBe(false);
    expect(query.get('limit')).toBe('60');
  });
});

describe('searchWindow', () => {
  const today = '2027-01-04';
  it('starts soonest today and pages three weeks at a time', () => {
    expect(searchWindow('soonest', today, 0)).toEqual({ start: today, days: 21, oneDay: false });
    expect(searchWindow('soonest', today, 1).start).toBe('2027-01-25');
  });

  it('looks a week, a month or six months ahead', () => {
    expect(searchWindow('1w', today, 0).start).toBe('2027-01-11');
    expect(searchWindow('1m', today, 0).start).toBe('2027-02-04');
    expect(searchWindow('6m', today, 0).start).toBe('2027-07-04');
  });

  it('starts at a recall due date, or today when it is overdue', () => {
    expect(searchWindow('due', today, 0, '2027-03-15').start).toBe('2027-03-15');
    expect(searchWindow('due', today, 0, '2026-12-01').start).toBe(today);
  });

  it('searches just the chosen day', () => {
    expect(searchWindow('date', today, 3, undefined, '2027-02-10')).toEqual({
      start: '2027-02-10',
      days: 1,
      oneDay: true,
    });
  });

  it('sends no start for today and midnight in the practice for a later day', () => {
    expect(startParam(today, today, 'America/Los_Angeles')).toBeUndefined();
    expect(startParam('2027-07-04', today, 'America/Los_Angeles')).toBe(
      '2027-07-04T00:00:00.000-07:00',
    );
  });
});
