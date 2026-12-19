import { describe, expect, it } from 'vitest';
import { openingQuery } from './schedule-api';

const base = {
  patientId: 'p',
  appointmentTypeId: 't',
  durationMinutes: 30,
  providerId: '',
  operatoryId: '',
  weeks: 4,
};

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
    const query = openingQuery({ ...base, weekdays: [0, 1, 2, 3, 4, 5, 6], weeks: 12 });
    expect(query.has('weekdays')).toBe(false);
    expect(query.get('days')).toBe('60');
  });
});
