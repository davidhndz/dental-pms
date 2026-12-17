import { z } from 'zod';
import { ApiError, getJson, post } from '../../lib/http';

const staffSessionSchema = z.object({
  staffId: z.uuid(),
  name: z.string(),
  roles: z.array(z.enum(['Administrator', 'FrontDesk', 'ClinicalProvider'])),
});

export type StaffSession = z.infer<typeof staffSessionSchema>;

export function canRecordPayments(session: StaffSession | null | undefined) {
  return !!session?.roles.some((role) => role === 'Administrator' || role === 'FrontDesk');
}

export const loginSchema = z.object({
  username: z.string().trim().min(1, 'Enter your username.').max(256),
  password: z.string().min(1, 'Enter your password.').max(256),
});

export type Credentials = z.infer<typeof loginSchema>;

export const STAFF_SESSION_KEY = ['staff-session'] as const;

export async function loadSession(signal: AbortSignal): Promise<StaffSession | null> {
  try {
    return await getJson('/auth/me', staffSessionSchema, signal);
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) return null;
    throw error;
  }
}

export async function signIn(credentials: Credentials): Promise<StaffSession> {
  const response = await post('/auth/login', credentials);
  return staffSessionSchema.parse(await response.json());
}

export async function signOut(): Promise<void> {
  try {
    await post('/auth/logout');
  } catch (error) {
    if (!(error instanceof ApiError && error.status === 401)) throw error;
  }
}
