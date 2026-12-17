import { describe, expect, it } from 'vitest';
import { loginSchema } from './staff-session';

describe('staff sign-in form', () => {
  it('trims the username and preserves the submitted password', () => {
    expect(loginSchema.parse({ username: ' frontdesk ', password: ' password ' })).toEqual({
      username: 'frontdesk',
      password: ' password ',
    });
  });

  it('rejects a blank username and missing password', () => {
    expect(loginSchema.safeParse({ username: ' ', password: '' }).success).toBe(false);
  });
});
