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

/** A PUT with no response body (204). Throws the server's problem as an ApiError when it fails. */
export async function put(path: string, body: object): Promise<void> {
  await sendMutation(path, 'PUT', body);
}

/** A DELETE with no response body. Throws the server's problem as an ApiError when it fails. */
export async function remove(path: string): Promise<void> {
  await sendMutation(path, 'DELETE');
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

let cachedToken: Promise<string> | undefined;

function csrfToken(): Promise<string> {
  cachedToken ??= getJson('/auth/csrf', z.object({ token: z.string() })).then(
    (result) => result.token,
    (error: unknown) => {
      cachedToken = undefined;
      throw error;
    },
  );
  return cachedToken;
}

export function resetCsrfToken() {
  cachedToken = undefined;
}

async function sendMutation(
  path: string,
  method: 'POST' | 'PUT' | 'DELETE',
  body?: object,
  retry = true,
): Promise<Response> {
  const token = await csrfToken();
  try {
    return await send(path, {
      method,
      headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
      body: body ? JSON.stringify(body) : undefined,
    });
  } catch (error) {
    // A rejected token was never accepted by the server, so one retry cannot repeat a change.
    if (retry && error instanceof ApiError && error.code === 'CSRF_INVALID') {
      resetCsrfToken();
      return sendMutation(path, method, body, false);
    }
    throw error;
  }
}

/** Uploads a file as the raw request body. A rejected CSRF token is refreshed and retried once. */
export async function postFile<Output>(
  path: string,
  file: File,
  schema: z.ZodType<Output>,
  retry = true,
): Promise<Output> {
  const token = await csrfToken();
  try {
    const response = await send(path, {
      method: 'POST',
      headers: { 'Content-Type': 'application/octet-stream', 'X-CSRF-TOKEN': token },
      body: file,
    });
    return schema.parse(await response.json());
  } catch (error) {
    if (retry && error instanceof ApiError && error.code === 'CSRF_INVALID') {
      resetCsrfToken();
      return postFile(path, file, schema, false);
    }
    throw error;
  }
}
