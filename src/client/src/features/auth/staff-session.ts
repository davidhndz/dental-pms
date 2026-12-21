import { z } from 'zod';
import { ApiError, getJson, post } from '../../lib/http';
import { setPracticeZone } from '../../lib/practice-time';

export const staffRoles = [
  'Administrator',
  'OfficeManager',
  'FrontDesk',
  'Billing',
  'ClinicalProvider',
  'Hygienist',
  'Assistant',
] as const;
export const roleLabels: Record<(typeof staffRoles)[number], string> = {
  Administrator: 'Administrator',
  OfficeManager: 'Office manager',
  FrontDesk: 'Front desk',
  Billing: 'Billing',
  ClinicalProvider: 'Dentist',
  Hygienist: 'Hygienist',
  Assistant: 'Dental assistant',
};

const staffSessionSchema = z.object({
  staffId: z.uuid(),
  name: z.string(),
  roles: z.array(z.enum(staffRoles)),
  permissions: z.array(z.string()).default([]),
  mfaEnabled: z.boolean().default(false),
  timezone: z.string().nullish(),
});

export type StaffSession = z.infer<typeof staffSessionSchema>;

export type Permission =
  | 'ManagePractice'
  | 'ClinicalRecords'
  | 'ManagePatientDemographics'
  | 'ManageAppointments'
  | 'RecordPayments'
  | 'ViewReports'
  | 'ViewAudit';

/** Whether the signed-in person holds a permission from the server's permission matrix. */
export function can(session: StaffSession | null | undefined, permission: Permission) {
  return !!session?.permissions.includes(permission);
}

export function canRecordPayments(session: StaffSession | null | undefined) {
  return can(session, 'RecordPayments');
}

export const loginSchema = z.object({
  username: z.string().trim().min(1, 'Enter your username.').max(256),
  password: z.string().min(1, 'Enter your password.').max(256),
  code: z.string().max(32).optional(),
});

export type Credentials = z.infer<typeof loginSchema>;

export const STAFF_SESSION_KEY = ['staff-session'] as const;

export async function loadSession(signal: AbortSignal): Promise<StaffSession | null> {
  try {
    const session = await getJson('/auth/me', staffSessionSchema, signal);
    setPracticeZone(session.timezone);
    return session;
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) return null;
    throw error;
  }
}

export async function signIn(credentials: Credentials): Promise<StaffSession> {
  const response = await post('/auth/login', credentials);
  const session = staffSessionSchema.parse(await response.json());
  setPracticeZone(session.timezone);
  return session;
}

export async function signOut(): Promise<void> {
  try {
    await post('/auth/logout');
  } catch (error) {
    if (!(error instanceof ApiError && error.status === 401)) throw error;
  }
}
