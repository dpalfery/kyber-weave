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
