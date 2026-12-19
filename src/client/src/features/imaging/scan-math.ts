/** Small, framework-free helpers for the scan viewer, kept apart from three.js so they are easy to test. */

export type ConditionName =
  | 'Decay'
  | 'ExistingRestoration'
  | 'Crown'
  | 'Missing'
  | 'Fracture'
  | 'Wear'
  | 'Watch'
  | 'Implant'
  | 'RootCanal'
  | 'Sealant';

const colors: Record<ConditionName, string> = {
  Decay: '#d1495b',
  ExistingRestoration: '#2f6fb3',
  Crown: '#7a4fb3',
  Missing: '#5b6b66',
  Fracture: '#c0611f',
  Wear: '#b08a1e',
  Watch: '#3d8fa3',
  Implant: '#4a5a8c',
  RootCanal: '#a3466e',
  Sealant: '#3f8f5a',
};

export function conditionColor(condition: ConditionName | null | undefined) {
  // A note without a condition gets a calm slate blue.
  return condition ? colors[condition] : '#5d6f99';
}

/** Camera distance that fits a sphere of this radius inside the view, with a little margin. */
export function fitDistance(
  radius: number,
  verticalFovDegrees: number,
  aspect: number,
  margin = 1.25,
) {
  const vertical = (verticalFovDegrees * Math.PI) / 180;
  const horizontal = 2 * Math.atan(Math.tan(vertical / 2) * Math.max(aspect, 0.1));
  const limiting = Math.min(vertical, horizontal);
  return (Math.max(radius, 0.001) * margin) / Math.sin(limiting / 2);
}

/** A press and release this close together is a click, not the end of an orbit drag. */
export function isClick(
  down: { x: number; y: number; time: number },
  up: { x: number; y: number; time: number },
) {
  return Math.hypot(up.x - down.x, up.y - down.y) < 6 && up.time - down.time < 600;
}

export function scanFormat(fileName: string): 'stl' | 'ply' | 'obj' | null {
  const extension = fileName.split('.').pop()?.toLowerCase();
  return extension === 'stl' || extension === 'ply' || extension === 'obj' ? extension : null;
}

/** Universal numbering: 1–16 upper, right to left as you face the patient; 17–32 lower, left to right. */
export function toothArch(number: number): 'upper' | 'lower' {
  return number <= 16 ? 'upper' : 'lower';
}
