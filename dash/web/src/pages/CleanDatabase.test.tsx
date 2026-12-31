// @vitest-environment happy-dom
// Issue #312 — Clean database control (RED): dialog opens from the coverage
// panel, shows scope and the fixed disclosures, confirms with the right body,
// disables while in flight, and reports busy/failure states without rendering
// remote response bodies.
//
// Issue #319 T13 (RED): re-ingest becomes an explicit operator choice. The
// confirm step carries an unchecked "Import folder history" checkbox and a
// weeks input (1..52, default 1). Unchecked ⇒ no `reingestWeeks` in the body at
// all (the server keeps its own default); checked ⇒ `reingestWeeks: <weeks>`.
// The disclosure may no longer promise an automatic re-ingest of "the last 7
// days" — an unconditional claim the operator never made.

import { afterEach, describe, expect, it, vi } from 'vitest'
import { render as renderDom, screen, fireEvent, cleanup, waitFor } from '@testing-library/react'
import { act } from 'react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { renderToStaticMarkup } from 'react-dom/server'
import type * as React from 'react'

import { CleanDatabaseControl } from '../components/maintenance/CleanDatabaseControl.js'
import type { KyberHarnessSummary } from '../lib/kyberApi.js'
import { createTestQueryClient } from '../test-utils/queryClient.js'

const HARNESSES: KyberHarnessSummary[] = [
  { harness: 'pi', name: 'Pi', sampleCount: 12 },
  { harness: 'cursor', name: 'Cursor', sampleCount: 3 },
] as KyberHarnessSummary[]

function renderWithQuery(ui: React.ReactElement) {
  const queryClient = createTestQueryClient()
  return renderDom(<QueryClientProvider client={queryClient}>{ui}</QueryClientProvider>)
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

// ---------------------------------------------------------------------------
// Issue #319: recorded request bodies, so a scope or a window can be asserted.
// ---------------------------------------------------------------------------

type RecordedCall = { url: string; method: string; body: Record<string, unknown> | null }

/** The shape this stub can answer with. Hand-written so a reply's `json` body is
 *  free-form; `Partial<Response>` would type `json` as the real method. */
type Reply = { ok?: boolean; status?: number; json?: unknown }

function stubCleanFetch(respond: (call: RecordedCall) => Reply): RecordedCall[] {
  const calls: RecordedCall[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init?: RequestInit) => {
      const call: RecordedCall = {
        url: String(url),
        method: init?.method ?? 'GET',
        body: init?.body ? (JSON.parse(String(init.body)) as Record<string, unknown>) : null,
      }
      calls.push(call)
      const reply = respond(call)
      return {
        ok: reply.ok ?? true,
        status: reply.status ?? 200,
        json: async () => reply.json ?? {},
      } as Response
    }),
  )
  return calls
}

describe('Issue #319: clean re-ingest is an explicit choice', () => {
  it('posts wipe-all with no reingestWeeks when the checkbox is left unchecked', async () => {
    const calls = stubCleanFetch(() => ({
      json: {
        harnesses: ['*'],
        wipe: { recordsDeleted: 0 },
        reingested: false,
        historyWeeks: null,
      },
    }))

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-wipe-all'))

    // The box ships unchecked and the weeks field still reads 1 — the default
    // only becomes a request when the operator opts in.
    const box = (await screen.findByTestId('clean-database-import-history')) as HTMLInputElement
    expect(box.checked).toBe(false)
    const weeks = (await screen.findByTestId('clean-database-import-weeks')) as HTMLInputElement
    expect(weeks.value).toBe('1')

    fireEvent.click(await screen.findByTestId('clean-database-confirm'))
    await waitFor(() => expect(calls).toHaveLength(1))
    expect(calls[0]!.body).toEqual({ all: true, confirm: true })
    expect(calls[0]!.body).not.toHaveProperty('reingestWeeks')
  })

  it('posts a per-harness multi-select scope with no reingestWeeks', async () => {
    const calls = stubCleanFetch(() => ({
      json: {
        harnesses: ['pi', 'cursor'],
        wipe: { recordsDeleted: 5 },
        reingested: false,
        historyWeeks: null,
      },
    }))

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-harness-pi'))
    fireEvent.click(await screen.findByTestId('clean-database-harness-cursor'))
    fireEvent.click(await screen.findByTestId('clean-database-confirm'))

    await waitFor(() => expect(calls).toHaveLength(1))
    expect(calls[0]!.url).toContain('/api/kyber/clean')
    expect(calls[0]!.method).toBe('POST')
    expect(calls[0]!.body).toEqual({ harnesses: ['pi', 'cursor'], confirm: true })
  })

  it('sends reingestWeeks when the checkbox is checked', async () => {
    const calls = stubCleanFetch(() => ({
      json: {
        harnesses: ['*'],
        wipe: { recordsDeleted: 1 },
        reingested: true,
        historyWeeks: 1,
      },
    }))

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-wipe-all'))
    fireEvent.click(await screen.findByTestId('clean-database-import-history'))
    fireEvent.click(await screen.findByTestId('clean-database-confirm'))

    await waitFor(() => expect(calls).toHaveLength(1))
    expect(calls[0]!.body).toEqual({ all: true, reingestWeeks: 1, confirm: true })
  })

  it('sends the operator-entered weeks with the clean', async () => {
    const calls = stubCleanFetch(() => ({
      json: {
        harnesses: ['*'],
        wipe: { recordsDeleted: 0 },
        reingested: true,
        historyWeeks: 4,
      },
    }))

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-wipe-all'))
    fireEvent.click(await screen.findByTestId('clean-database-import-history'))
    fireEvent.change(await screen.findByTestId('clean-database-import-weeks'), {
      target: { value: '4' },
    })
    fireEvent.click(await screen.findByTestId('clean-database-confirm'))

    await waitFor(() => expect(calls).toHaveLength(1))
    expect(calls[0]!.body).toMatchObject({ reingestWeeks: 4 })
  })

  // A window the server rejects (0, 53, fractional) must not leave the browser
  // to find out: the confirm is blocked, so no destructive request is sent.
  it.each([
    ['zero', '0'],
    ['above a year', '53'],
    ['fractional', '1.5'],
  ])('blocks confirm on a %s weeks value and sends nothing', async (_label, value) => {
    const calls = stubCleanFetch(() => ({ json: {} }))

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-wipe-all'))
    fireEvent.click(await screen.findByTestId('clean-database-import-history'))
    fireEvent.change(await screen.findByTestId('clean-database-import-weeks'), {
      target: { value },
    })

    const confirm = await screen.findByTestId('clean-database-confirm')
    expect(confirm).toBeDisabled()
    fireEvent.click(confirm)
    expect(calls).toHaveLength(0)
  })

  it('stops promising an automatic seven-day re-ingest in the disclosure', async () => {
    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))

    const dialog = await screen.findByTestId('clean-database-dialog')
    const text = dialog.textContent ?? ''
    // The irreversible facts stay.
    expect(text).toMatch(/cannot be undone/i)
    expect(text).toMatch(/no backup/i)
    expect(text).toMatch(/OTLP/i)
    // The unconditional re-ingest promise does not: it is now opt-in and
    // operator-chosen, so "automatic", a fixed 7-day window, or an implied
    // re-ingest of any fixed window would all misdescribe the behaviour.
    expect(text).not.toMatch(/automatic/i)
    expect(text).not.toMatch(/last 7 days/i)
    expect(text).not.toMatch(/re-?ingests? the last/i)
  })
})

describe('Issue #312: Clean database control', () => {
  it('renders a Wipe database button', () => {
    const html = renderToStaticMarkup(
      <QueryClientProvider client={new QueryClient()}>
        <CleanDatabaseControl harnesses={HARNESSES} />
      </QueryClientProvider>,
    )
    // Named for what it does: the control sits in the Maintenance panel beside
    // "Refresh data now", and "clean" beside a refresh reads as the same kind
    // of action.
    expect(html).toContain('Wipe database')
    expect(html).toContain('data-testid="clean-database-button"')
  })

  it('opens a dialog with scope and the fixed disclosures', async () => {
    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)

    fireEvent.click(await screen.findByTestId('clean-database-button'))

    const dialog = await screen.findByTestId('clean-database-dialog')
    expect(dialog.getAttribute('role')).toBe('dialog')
    expect(dialog.textContent).toMatch(/cannot be undone/i)
    expect(dialog.textContent).toMatch(/no backup/i)
    expect(dialog.textContent).toMatch(/OTLP/i)
    expect(await screen.findByTestId('clean-database-harness-pi')).toBeDefined()
    expect(await screen.findByTestId('clean-database-wipe-all')).toBeDefined()
    // Nothing selectable yet: confirm stays disabled until a scope is chosen.
    expect(await screen.findByTestId('clean-database-confirm')).toBeDisabled()
  })

  it('confirms a harness wipe with the right body and reports counts', async () => {
    const posted: unknown[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => {
        posted.push(true)
        return {
          ok: true,
          json: async () => ({
            harnesses: ['pi'],
            wipe: { recordsDeleted: 3 },
            reingested: true,
            historyWeeks: 1,
          }),
        } as Response
      }),
    )

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-harness-pi'))

    const confirm = await screen.findByTestId('clean-database-confirm')
    expect(confirm).not.toBeDisabled()
    fireEvent.click(confirm)

    await waitFor(() => expect(posted).toHaveLength(1))
    const status = await screen.findByTestId('clean-database-status')
    expect(status.textContent).toMatch(/3 records wiped/)
    expect(status.textContent).toMatch(/pi/)
  })

  it.each([
    [
      { harnesses: ['*'] },
      'Wiped (all harnesses); the number of records was not reported. Whether history was re-ingested was not reported.',
    ],
    [{ harnesses: ['pi'], wipe: { recordsDeleted: 3 }, reingested: false, historyWeeks: 2, failedUnits: 0 }, '3 records wiped (pi). Re-ingestion skipped.'],
    [
      { harnesses: ['pi'], wipe: { recordsDeleted: 3 }, reingested: false, failedUnits: 2 },
      '3 records wiped (pi). Re-ingestion skipped. 2 sources could not be read (see Problems).',
    ],
    [{ harnesses: ['pi'], wipe: { recordsDeleted: 3 }, reingested: true, failedUnits: 0 }, '3 records wiped (pi). Re-ingesting folder history.'],
    [
      { harnesses: ['pi'], wipe: { recordsDeleted: 3 }, reingested: true, historyWeeks: 2, failedUnits: 1 },
      '3 records wiped (pi). Re-ingesting the last 2 weeks. 1 source could not be read (see Problems).',
    ],
    [
      { harnesses: ['pi'], wipe: { recordsDeleted: 0 }, reingested: true, historyWeeks: 1, failedUnits: 0 },
      '0 records wiped (pi). Re-ingesting the last 1 week.',
    ],
    [
      { harnesses: ['pi'], wipe: { recordsDeleted: -3 }, reingested: true, historyWeeks: 1 },
      'Wiped (pi); the number of records was not reported. Re-ingesting the last 1 week. The number of sources that could not be read was not reported.',
    ],
    [
      { harnesses: ['pi'], wipe: { recordsDeleted: 2.9 }, reingested: true, historyWeeks: 1, failedUnits: -2 },
      'Wiped (pi); the number of records was not reported. Re-ingesting the last 1 week. The number of sources that could not be read was not reported.',
    ],
  ])('states what the clean reported and never makes up a count (%j)', async (json, line) => {
    stubCleanFetch(() => ({ json }))

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-wipe-all'))
    fireEvent.click(await screen.findByTestId('clean-database-confirm'))

    expect((await screen.findByTestId('clean-database-status')).textContent).toBe(line)
  })

  it('disables confirm while the clean is in flight', async () => {
    let resolveClean: (value: Response) => void = () => {}
    const cleanPromise = new Promise<Response>((resolve) => {
      resolveClean = resolve
    })
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => cleanPromise),
    )

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-wipe-all'))
    fireEvent.click(await screen.findByTestId('clean-database-confirm'))

    await waitFor(() => expect(screen.getByTestId('clean-database-confirm')).toBeDisabled())

    resolveClean({
      ok: true,
      json: async () => ({
        harnesses: ['*'],
        wipe: { recordsDeleted: 0 },
        reingested: true,
        historyWeeks: 1,
      }),
    } as Response)
    await waitFor(() => expect(screen.queryByTestId('clean-database-dialog')).toBeNull())
  })

  it('issues only one clean request on rapid double-confirm', async () => {
    let resolveClean: (value: Response) => void = () => {}
    const cleanPromise = new Promise<Response>((resolve) => {
      resolveClean = resolve
    })
    const fetchMock = vi.fn(async () => cleanPromise)
    vi.stubGlobal('fetch', fetchMock)

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-wipe-all'))
    const confirm = await screen.findByTestId('clean-database-confirm')
    // Both clicks land before React re-renders, so the render-gated `disabled`
    // cannot stop the second one — only an in-handler guard can.
    await act(async () => {
      fireEvent.click(confirm)
      fireEvent.click(confirm)
    })

    expect(fetchMock).toHaveBeenCalledTimes(1)

    resolveClean({
      ok: true,
      json: async () => ({
        harnesses: ['*'],
        wipe: { recordsDeleted: 0 },
        reingested: true,
        historyWeeks: 1,
      }),
    } as Response)
    await waitFor(() => expect(screen.queryByTestId('clean-database-dialog')).toBeNull())
  })

  it.each([
    ['busy', 'Clean did not run. Another job is already running. Try again when it finishes.'],
    ['hosted-elsewhere', 'Clean did not run. Another KyberDash process on this machine runs the jobs.'],
  ])('says why a clean was refused (%s) without remote bodies', async (outcome, line) => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => ({ ok: false, status: 409, json: async () => ({ outcome, error: 'held by pid 4242' }) }) as Response),
    )

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-wipe-all'))
    fireEvent.click(await screen.findByTestId('clean-database-confirm'))

    const status = await screen.findByTestId('clean-database-status')
    expect(status.textContent).toBe(line)
  })

  it('reports failure without remote bodies', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => ({ ok: false, status: 500, json: async () => ({ error: 'Clean failed: boom' }) }) as Response),
    )

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-wipe-all'))
    fireEvent.click(await screen.findByTestId('clean-database-confirm'))

    const status = await screen.findByTestId('clean-database-status')
    expect(status.textContent).toMatch(/failed/i)
    expect(status.textContent).not.toContain('boom')
  })

  it.each([
    ['a complete clean', false, 200, { harnesses: ['*'], wipe: { recordsDeleted: 3 }, reingested: false }, 'status'],
    ['a complete clean and import', true, 200, { harnesses: ['*'], wipe: { recordsDeleted: 3 }, reingested: true, historyWeeks: 1, failedUnits: 0 }, 'status'],
    ['sources left unread', true, 200, { harnesses: ['*'], wipe: { recordsDeleted: 3 }, reingested: true, historyWeeks: 1, failedUnits: 2 }, 'alert'],
    ['unread sources not reported', true, 200, { harnesses: ['*'], wipe: { recordsDeleted: 3 }, reingested: true, historyWeeks: 1 }, 'alert'],
    ['an import that did not happen', true, 200, { harnesses: ['*'], wipe: { recordsDeleted: 3 }, reingested: false }, 'alert'],
    ['a record count not reported', false, 200, { harnesses: ['*'], reingested: false }, 'alert'],
    ['an import not reported', false, 200, { harnesses: ['*'], wipe: { recordsDeleted: 3 } }, 'alert'],
    ['a refusal', false, 409, { outcome: 'busy' }, 'alert'],
    ['a failure', false, 500, { error: 'boom' }, 'alert'],
  ])('announces the result to a screen reader: %s', async (_name, importHistory, httpStatus, json, role) => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => ({ ok: httpStatus === 200, status: httpStatus, json: async () => json }) as Response),
    )

    renderWithQuery(<CleanDatabaseControl harnesses={HARNESSES} />)
    // The region is there before the result, or its text would not be announced.
    const region = screen.getByTestId('clean-database-announcement')
    expect(region.getAttribute('role')).toBe('status')
    expect(region.textContent).toBe('')
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    fireEvent.click(await screen.findByTestId('clean-database-wipe-all'))
    if (importHistory) fireEvent.click(await screen.findByTestId('clean-database-import-history'))
    fireEvent.click(await screen.findByTestId('clean-database-confirm'))

    expect(region.contains(await screen.findByTestId('clean-database-status'))).toBe(true)
    expect(region.getAttribute('role')).toBe(role)

    // Opening the dialog again clears the result, so nothing old is announced with the next one.
    fireEvent.click(await screen.findByTestId('clean-database-button'))
    expect(region.textContent).toBe('')
    expect(region.getAttribute('role')).toBe('status')
  })
})
