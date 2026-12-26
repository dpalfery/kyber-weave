import { vi } from 'vitest'

export type FetchCall = { url: string; init: RequestInit | undefined }

/** Answers every `fetch` with one JSON reply and records the calls. Undo with `vi.unstubAllGlobals()`. */
export function stubJsonFetch(status: number, body: unknown): FetchCall[] {
  const calls: FetchCall[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init?: RequestInit) => {
      calls.push({ url, init })
      return new Response(JSON.stringify(body), {
        status,
        headers: { 'content-type': 'application/json' },
      })
    }),
  )
  return calls
}

/** Answers every `fetch` with what `handler` returns for its URL. Undo with `vi.unstubAllGlobals()`. */
export function stubFetchHandler(handler: (url: string) => Response): ReturnType<typeof vi.fn> {
  const fetchMock = vi.fn((input: unknown) => Promise.resolve(handler(String(input))))
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

/** The part of a JSON `Response` the API client reads. */
export function jsonResponse(body: unknown, status = 200): Response {
  return { ok: status >= 200 && status < 300, status, json: async () => body } as unknown as Response
}
