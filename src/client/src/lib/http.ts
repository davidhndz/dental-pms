import { z } from 'zod';

const problemSchema = z.object({
  title: z.string().optional(),
  detail: z.string().optional(),
  code: z.string().optional(),
});

export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string | undefined,
    message: string,
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

async function send(path: string, options: RequestInit = {}): Promise<Response> {
  const response = await fetch(`/api/v1${path}`, {
    ...options,
    credentials: 'same-origin',
    cache: 'no-store',
  });

  if (!response.ok) {
    const body: unknown = await response.json().catch(() => undefined);
    const problem = problemSchema.safeParse(body);
    const details = problem.success ? problem.data : undefined;
    throw new ApiError(
      response.status,
      details?.code,
      details?.detail ?? details?.title ?? 'Request failed.',
    );
  }

  return response;
}

export async function getJson<Output>(
  path: string,
  schema: z.ZodType<Output>,
  signal?: AbortSignal,
): Promise<Output> {
  const response = await send(path, { signal });
  return schema.parse(await response.json());
}

export async function post(path: string, body?: object): Promise<Response> {
  return sendMutation(path, 'POST', body);
}

export async function writeJson<Output>(
  path: string,
  method: 'POST' | 'PUT',
  body: object,
  schema: z.ZodType<Output>,
): Promise<Output> {
  const response = await sendMutation(path, method, body);
  return schema.parse(await response.json());
}

async function sendMutation(
  path: string,
  method: 'POST' | 'PUT',
  body?: object,
): Promise<Response> {
  const { token } = await getJson('/auth/csrf', z.object({ token: z.string() }));
  return send(path, {
    method,
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
    body: body ? JSON.stringify(body) : undefined,
  });
}
