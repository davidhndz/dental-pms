import { z } from 'zod';
import { ApiError, getJson, post, postFile, writeJson } from '../../lib/http';
import { toothCondition, toothSurface } from '../clinical/chart-api';

export const scanSummary = z.object({
  id: z.uuid(),
  fileName: z.string(),
  format: z.string(),
  sizeBytes: z.number(),
  uploadedAt: z.string(),
  arch: z.enum(['upper', 'lower']).nullable().optional(),
  /** Labelled scans know which tooth each triangle belongs to, so a click can pick the tooth. */
  hasToothMap: z.boolean().optional(),
});
const vector = z.tuple([z.number(), z.number(), z.number()]);
export const scanMarker = z.object({
  id: z.uuid(),
  scanId: z.uuid(),
  findingId: z.uuid(),
  toothNumber: z.number(),
  condition: toothCondition.nullable(),
  surfaces: z.array(toothSurface),
  note: z.string().nullable(),
  resolved: z.boolean(),
  point: vector,
  normal: vector,
  createdAt: z.string(),
});

export type ScanSummary = z.infer<typeof scanSummary>;
export type ScanMarker = z.infer<typeof scanMarker>;
export type Vector3Tuple = z.infer<typeof vector>;

export const imagingKeys = {
  scans: (patientId: string) => ['scans', patientId],
  markers: (scanId: string) => ['scan-markers', scanId],
  bytes: (scanId: string) => ['scan-bytes', scanId],
  teeth: (scanId: string) => ['scan-teeth', scanId],
  teethAt: (url: string) => ['scan-teeth-at', url],
  segmentation: (scanId: string) => ['scan-segmentation', scanId],
  segmentationStatus: ['segmentation-status'],
};

// Demo branch: tooth segmentation by the iMeshSegNet service.
const toothScore = z.object({
  tooth: z.number(),
  dice: z.number(),
  modelCalledIt: z.number().nullable(),
});
export const segmentation = z.object({
  scanId: z.uuid(),
  model: z.string(),
  seconds: z.number(),
  inferenceSeconds: z.number(),
  simplifiedTriangles: z.number(),
  triangles: z.number(),
  heldOut: z.boolean().nullable(),
  createdAt: z.string(),
  hasReference: z.boolean(),
  /** The patient's scan uses these labels for clicks, the chart and notes. */
  labelsOnRecord: z.boolean(),
  score: z
    .object({
      meanToothDice: z.number(),
      teethVsGumDice: z.number(),
      trianglesCorrect: z.number(),
      expertTeeth: z.number(),
      modelTeeth: z.number(),
      teeth: z.array(toothScore),
    })
    .nullable(),
});
export type Segmentation = z.infer<typeof segmentation>;

export const getSegmentationStatus = (signal?: AbortSignal) =>
  getJson('/segmentation', z.object({ enabled: z.boolean() }), signal);

/** The saved result for a scan, or null when it hasn't been segmented yet. */
export async function getSegmentation(
  scanId: string,
  signal?: AbortSignal,
  inbox = false,
): Promise<Segmentation | null> {
  try {
    return await getJson(
      `/${inbox ? 'scan-inbox' : 'scans'}/${scanId}/segmentation`,
      segmentation,
      signal,
    );
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) return null;
    throw error;
  }
}

export const runSegmentation = (scanId: string) =>
  writeJson(`/scans/${scanId}/segmentation`, 'POST', {}, segmentation);

/** Tooth labels from a URL, in the same layout as the expert tooth map (the model's, or the reference). */
export async function toothMapAt(url: string, signal: AbortSignal): Promise<Uint8Array> {
  const response = await fetch(url, { credentials: 'same-origin', signal });
  if (!response.ok)
    throw new ApiError(response.status, undefined, 'Unable to load the tooth labels.');
  return new Uint8Array(await response.arrayBuffer());
}

export function listScans(patientId: string, signal: AbortSignal) {
  return getJson(`/patients/${patientId}/scans`, z.array(scanSummary), signal);
}

export function uploadScan(patientId: string, file: File, arch: 'upper' | 'lower' | '') {
  const query = new URLSearchParams({ fileName: file.name });
  if (arch) query.set('arch', arch);
  return postFile(`/patients/${patientId}/scans?${query}`, file, scanSummary);
}

/** The raw mesh file. Kept out of React Query's JSON path because it can be tens of megabytes. */
export async function scanBytes(
  scanId: string,
  signal: AbortSignal,
  url?: string,
): Promise<ArrayBuffer> {
  const response = await fetch(url ?? `/api/v1/scans/${scanId}`, {
    credentials: 'same-origin',
    cache: 'no-store',
    signal,
  });
  if (!response.ok) throw new ApiError(response.status, undefined, 'Unable to load the scan.');
  return response.arrayBuffer();
}

/** One byte per triangle in file order: the Universal tooth number, or 0 for gum. */
export async function scanToothMap(scanId: string, signal: AbortSignal): Promise<Uint8Array> {
  const response = await fetch(`/api/v1/scans/${scanId}/teeth`, {
    credentials: 'same-origin',
    signal,
  });
  if (!response.ok) throw new ApiError(response.status, undefined, 'Unable to load the tooth map.');
  return new Uint8Array(await response.arrayBuffer());
}

export function listMarkers(scanId: string, signal: AbortSignal) {
  return getJson(`/scans/${scanId}/markers`, z.array(scanMarker), signal);
}

export async function createMarker(
  scanId: string,
  values: { findingId: string; point: Vector3Tuple; normal: Vector3Tuple },
) {
  const response = await post(`/scans/${scanId}/markers`, values);
  return scanMarker.parse(await response.json());
}

export function formatBytes(bytes: number) {
  if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}
