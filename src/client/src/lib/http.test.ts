import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { post, resetCsrfToken } from './http';

function reply(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status });
}

describe('mutation requests', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    resetCsrfToken();
    vi.stubGlobal('fetch', fetchMock);
  });

  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it('fetches the CSRF token once and reuses it', async () => {
    fetchMock.mockImplementation((input) =>
      Promise.resolve(String(input).endsWith('/auth/csrf') ? reply({ token: 'one' }) : reply({})),
    );

    await post('/a');
    await post('/b');

    const tokenRequests = fetchMock.mock.calls.filter(([input]) =>
      String(input).endsWith('/auth/csrf'),
    );
    expect(tokenRequests).toHaveLength(1);
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  it('refreshes a rejected token and retries once', async () => {
    let issued = 0;
    fetchMock.mockImplementation((input, init) => {
      if (String(input).endsWith('/auth/csrf'))
        return Promise.resolve(reply({ token: `t${++issued}` }));
      const sent = (init?.headers as Record<string, string>)['X-CSRF-TOKEN'];
      return Promise.resolve(
        sent === 't1' ? reply({ code: 'CSRF_INVALID', title: 'Rejected' }, 400) : reply({}),
      );
    });

    const response = await post('/change');

    expect(response.ok).toBe(true);
    expect(issued).toBe(2);
  });
});
