import { DateTime } from 'luxon';
import type { CaseStage } from './production-api';

export const stageLabel: Record<CaseStage, string> = {
  NeedsOrder: 'Needs order',
  Waiting: 'Waiting to be scheduled',
  Scheduled: 'Scheduled',
  Printing: 'Printing',
  Unloading: 'Unloading',
  Finishing: 'Wash and cure',
  Ready: 'Ready for fitting',
  Fitted: 'Fitted',
  Failed: 'Print failed',
};

export const inProgress = (stage: CaseStage) =>
  stage === 'Printing' || stage === 'Unloading' || stage === 'Finishing';

/** "Today 2:10 PM", "Tomorrow 9:30 AM", "Wed, Dec 18 9:30 AM". */
export function whenLabel(instant: string, zone: string, now: DateTime = DateTime.now()) {
  const time = DateTime.fromISO(instant, { zone });
  const today = now.setZone(zone).startOf('day');
  const days = Math.round(time.startOf('day').diff(today, 'days').days);
  const clock = time.toFormat('h:mm a');
  if (days === 0) return `Today ${clock}`;
  if (days === 1) return `Tomorrow ${clock}`;
  if (days === -1) return `Yesterday ${clock}`;
  return `${time.toFormat('ccc, LLL d')} ${clock}`;
}

export function clockLabel(instant: string, zone: string) {
  return DateTime.fromISO(instant, { zone }).toFormat('h:mm a');
}

export const blockLabel: Record<string, string> = {
  Setup: 'Setup',
  Print: 'Printing',
  Unload: 'Unload',
  'Wash and cure': 'Wash and cure',
};
