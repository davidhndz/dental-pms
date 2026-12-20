import { z } from 'zod';
import { getJson, postFile, remove, writeJson } from '../../lib/http';

export const imageKinds = ['Bitewing', 'Periapical', 'Panoramic', 'Photo', 'Other'] as const;
export type ImageKind = (typeof imageKinds)[number];

const clinicalImage = z.object({
  id: z.uuid(),
  patientId: z.uuid(),
  kind: z.enum(imageKinds),
  teeth: z.array(z.number()),
  takenAt: z.string(),
  fileName: z.string(),
  contentType: z.string(),
  sizeBytes: z.number(),
  notes: z.string().nullable(),
  pixelSpacingMm: z.number().nullable(),
  uploadedBy: z.string(),
  uploadedAt: z.string(),
  annotations: z.number(),
  version: z.uuid(),
});
export type ClinicalImage = z.infer<typeof clinicalImage>;

const annotation = z.object({
  id: z.uuid(),
  kind: z.enum(['note', 'measure']),
  x1: z.number(),
  y1: z.number(),
  x2: z.number().nullable(),
  y2: z.number().nullable(),
  text: z.string().nullable(),
  author: z.string(),
  createdAt: z.string(),
  mine: z.boolean(),
});
export type ImageAnnotation = z.infer<typeof annotation>;

export const imageKeys = {
  list: (patientId: string, tooth?: number) => ['images', patientId, tooth ?? 'all'] as const,
  annotations: (imageId: string) => ['image-annotations', imageId] as const,
};

export const imageUrl = (id: string) => `/api/v1/images/${id}/file`;

export function listImages(patientId: string, tooth: number | undefined, signal: AbortSignal) {
  return getJson(
    `/patients/${patientId}/images${tooth ? `?tooth=${tooth}` : ''}`,
    z.array(clinicalImage),
    signal,
  );
}

export function uploadImage(
  patientId: string,
  file: File,
  values: { kind: ImageKind; teeth: number[]; takenAt: string },
) {
  const query = new URLSearchParams({
    fileName: file.name,
    kind: values.kind,
    teeth: values.teeth.join(','),
  });
  if (values.takenAt) query.set('takenAt', values.takenAt);
  return postFile(`/patients/${patientId}/images?${query}`, file, clinicalImage);
}

export function updateImage(
  image: ClinicalImage,
  values: {
    kind: ImageKind;
    teeth: number[];
    takenAt: string;
    notes: string | null;
    pixelSpacingMm: number | null;
  },
) {
  return writeJson(
    `/images/${image.id}`,
    'PUT',
    { ...values, expectedVersion: image.version },
    clinicalImage,
  );
}

export function listAnnotations(imageId: string, signal: AbortSignal) {
  return getJson(`/images/${imageId}/annotations`, z.array(annotation), signal);
}

export function addAnnotation(
  imageId: string,
  values: {
    kind: 'note' | 'measure';
    x1: number;
    y1: number;
    x2?: number;
    y2?: number;
    text?: string;
  },
) {
  return writeJson(`/images/${imageId}/annotations`, 'POST', values, annotation);
}

export function deleteAnnotation(id: string) {
  return remove(`/image-annotations/${id}`);
}

/** "2, 3, 30" or "2-5, 28-31" into Universal tooth numbers; null when something isn't a tooth. */
export function parseTeeth(text: string): number[] | null {
  const teeth = new Set<number>();
  for (const part of text.split(/[,\s]+/).filter(Boolean)) {
    const range = /^(\d{1,2})-(\d{1,2})$/.exec(part);
    const [from, to] = range ? [Number(range[1]), Number(range[2])] : [Number(part), Number(part)];
    if (!Number.isInteger(from) || !Number.isInteger(to) || from < 1 || to > 32 || from > to)
      return null;
    for (let tooth = from; tooth <= to; tooth++) teeth.add(tooth);
  }
  return [...teeth].sort((a, b) => a - b);
}

/** Length of a measurement in millimetres when the spacing is known, otherwise in pixels. */
export function measureLabel(
  mark: Pick<ImageAnnotation, 'x1' | 'y1' | 'x2' | 'y2'>,
  size: { width: number; height: number },
  spacingMm: number | null,
) {
  const dx = ((mark.x2 ?? mark.x1) - mark.x1) * size.width;
  const dy = ((mark.y2 ?? mark.y1) - mark.y1) * size.height;
  const pixels = Math.hypot(dx, dy);
  return spacingMm ? `${(pixels * spacingMm).toFixed(1)} mm` : `${Math.round(pixels)} px`;
}

/** Where each image belongs in the standard full-mouth series layout. */
export function seriesSlot(image: Pick<ClinicalImage, 'kind' | 'teeth'>) {
  if (image.kind === 'Panoramic') return 'pano';
  if (image.kind === 'Bitewing') {
    const right = image.teeth.filter((t) => t <= 8 || t >= 25).length;
    return right >= image.teeth.length / 2 ? 'bw-right' : 'bw-left';
  }
  if (image.kind === 'Periapical') {
    const upper = image.teeth.filter((t) => t <= 16).length >= image.teeth.length / 2;
    const mid =
      image.teeth.reduce((sum, t) => sum + (t <= 16 ? t : 33 - t), 0) / (image.teeth.length || 1);
    const side = mid <= 5.5 ? 'right' : mid >= 11.5 ? 'left' : 'front';
    return `pa-${upper ? 'upper' : 'lower'}-${side}`;
  }
  return 'other';
}

/** Position along the arch from the patient's right (1) to left (16), the order films are mounted in. */
export const archPosition = (tooth: number) => (tooth <= 16 ? tooth : 33 - tooth);

/**
 * A full-mouth series as dentists mount it: every upper periapical in a row from the patient's right to left, the
 * bitewings, then the lower periapicals in the same order. The panoramic, when there is one, sits on top.
 */
export function seriesRows<T extends Pick<ClinicalImage, 'kind' | 'teeth'>>(images: T[]) {
  const rows = {
    pano: undefined as T | undefined,
    bwRight: undefined as T | undefined,
    bwLeft: undefined as T | undefined,
    upper: [] as T[],
    lower: [] as T[],
  };
  for (const image of images) {
    const slot = seriesSlot(image);
    if (slot === 'pano') rows.pano ??= image;
    else if (slot === 'bw-right') rows.bwRight ??= image;
    else if (slot === 'bw-left') rows.bwLeft ??= image;
    else if (slot.startsWith('pa-upper')) rows.upper.push(image);
    else if (slot.startsWith('pa-lower')) rows.lower.push(image);
  }
  const centre = (image: T) =>
    image.teeth.reduce((sum, tooth) => sum + archPosition(tooth), 0) / (image.teeth.length || 1);
  rows.upper.sort((a, b) => centre(a) - centre(b));
  rows.lower.sort((a, b) => centre(a) - centre(b));
  return rows;
}
