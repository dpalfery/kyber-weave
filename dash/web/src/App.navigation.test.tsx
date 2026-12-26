// @vitest-environment happy-dom
/**
 * The shell has ONE harness selector, and it is a scope rather than a link.
 *
 * Choosing a harness narrows Context Doctor and Sessions where they stand —
 * it never walks away from Sessions into the harness detail route — the choice
 * survives switching between those two tabs, and a session picked under one
 * harness is dropped rather than shown under the next.
 *
 * It also owns the shape of the shell: one navigation row carrying every
 * destination including Compare, scrolled sideways below the wide breakpoint,
 * no left rail at any width, and a main column that takes the space the rail
 * used to hold.
 */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import * as React from 'react'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClientProvider } from '@tanstack/react-query'

import type { ContextDoctorProps } from '@/pages/ContextDoctor'
import type { KyberHarnessSummary, KyberRunSummary, KyberSessionSummary } from '@/lib/kyberApi'
// The paged sessions client is destructured from the module namespace: the
// explorer's page function does not exist yet, so the binding is the missing
// symbol this RED run reads (the named imports below already exist).
import * as kyberApi from '@/lib/kyberApi'
import { fetchHarnesses, fetchKyberSession, fetchKyberSessionTurns, fetchRuns } from '@/lib/kyberApi'

// No DashboardTools mock: PI's header tools are mounted for real, because the
// defect this suite guards is what a narrow row does to those two controls. A
// stubbed empty div would have shown the shell renders *a* group and nothing
// more. DashboardTools only issues its reads once a panel is opened, so no test
// here reaches the API.

vi.mock('@/lib/kyberApi', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/lib/kyberApi')>()
  return { ...actual, fetchHarnesses: vi.fn(), fetchKyberSessionPage: vi.fn(), fetchKyberSession: vi.fn(), fetchRuns: vi.fn() }
})

/**
 * The props the shell hands Context Doctor, echoed into the DOM.
 * Pins the shell's call site against the doctor's public props.
 */
type ScopedDoctorProps = ContextDoctorProps

vi.mock('@/pages/ContextDoctor', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/pages/ContextDoctor')>()
  return {
    ...actual,
    ContextDoctor: ({ activeHarness, sessionId, onSessionChange, onSelectRun, onSelectFinding, onSelectTurn }: ScopedDoctorProps) =>
      React.createElement('div', {
        'data-testid': 'doctor-probe',
        'data-active-harness': activeHarness ?? '',
        'data-session-id': sessionId ?? '',
        'data-session-change': onSessionChange === undefined ? 'absent' : 'present',
        'data-select-run': onSelectRun === undefined ? 'absent' : 'present',
        'data-select-finding': onSelectFinding === undefined ? 'absent' : 'present',
        'data-select-turn': onSelectTurn === undefined ? 'absent' : 'present',
      }, React.createElement('button', {
        type: 'button',
        'data-testid': 'doctor-pick-session',
        onClick: () => onSessionChange?.('sess-picked-in-doctor'),
      }, 'Pick a session')),
  }
})

import { App } from './App.js'
import { createTestQueryClient } from './test-utils/queryClient.js'

const harnessSummary = (harness: string, sampleCount: number, name?: string): KyberHarnessSummary => ({
  harness,
  sampleCount,
  measurability: {},
  ...(name ? { name } : {}),
})

const session = (harness: string, suffix = ''): KyberSessionSummary => ({
  session_id: `sess-${harness}${suffix}`,
  harness,
  label: `${harness} session${suffix}`,
  started: '2026-03-01T12:00:00.000Z',
  turn_count: 3,
  cost_usd: 0.185,
})

/**
 * The session store the stubbed page route answers from, filtered the way the
 * engine filters: by harness and by the search text, server-side. The shell
 * sends the scope; the store decides what it holds.
 */
let sessionStore: KyberSessionSummary[] = []

function serveSessionStore(rows: KyberSessionSummary[]): void {
  sessionStore = rows
}

/** The page envelope the sessions paging route serves, built to its shape. */
function sessionPageOf(rows: KyberSessionSummary[]) {
  return { entries: rows, data: rows, total: rows.length, page: 1, limit: 100 }
}

const harnesses = [harnessSummary('codex', 40), harnessSummary('claude-code', 12)]
const sessions = [session('codex'), session('claude-code'), session('codex', '-second')]

/**
 * Two runs on two harnesses, so Compare has inventory to filter. The A/B
 * harness filters are Compare's own and independent of each other: picking a
 * harness on one side must not narrow the other.
 */
const runs = (['codex', 'claude-code'] as const).map((harness, idx): KyberRunSummary => ({
  runId: `run-${harness}`,
  harness,
  label: `${harness} run`,
  groupingBasis: 'explicit',
  started: '2026-03-01T12:00:00.000Z',
  turnCount: 2 + idx,
}))

const mockedHarnesses = vi.mocked(fetchHarnesses)
const { fetchKyberSessionPage } = kyberApi
const mockedSessionPage = vi.mocked(fetchKyberSessionPage)
const mockedSession = vi.mocked(fetchKyberSession)
const mockedRuns = vi.mocked(fetchRuns)

function renderApp(props: Parameters<typeof App>[0] = {}) {
  const client = createTestQueryClient()
  return render(
    <QueryClientProvider client={client}>
      <App {...props} />
    </QueryClientProvider>,
  )
}

/** The strip renders once the harness query resolves, so wait for it. */
async function harnessTab(harness: string) {
  return screen.findByTestId(`harness-tab-${harness}`)
}

function doctorProbe(): HTMLElement {
  return screen.getByTestId('doctor-probe')
}

beforeEach(() => {
  // Every read this suite does not mock answers as an unavailable engine, so no test opens a socket.
  vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(new Response('{}', { status: 503 }))))
  mockedHarnesses.mockResolvedValue(harnesses)
  serveSessionStore(sessions)
  mockedSessionPage.mockImplementation((opts?: { page?: number; limit?: number; harness?: string | null; q?: string }) => {
    const { harness, q } = opts ?? {}
    let rows = sessionStore
    if (harness && harness !== 'all') {
      rows = rows.filter((s) => (s.harness ?? '').toLowerCase() === harness.toLowerCase())
    }
    if (q) {
      const wanted = q.toLowerCase()
      rows = rows.filter((s) => (s.label ?? '').toLowerCase().includes(wanted) || s.session_id.toLowerCase().includes(wanted))
    }
    return Promise.resolve(sessionPageOf(rows))
  })
  mockedRuns.mockResolvedValue(runs)
  mockedSession.mockResolvedValue({
    id: 'sess-detail',
    session_id: 'sess-detail',
    harness: 'codex',
    summary: { turn_count: 0, cost: { usd: 0, basis: 'published_rates', status: 'ok' } },
    turns: [],
    tools: [],
    timeline: [],
  } as Awaited<ReturnType<typeof fetchKyberSession>>)
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.clearAllMocks()
})

describe('one harness selector scopes the shell', () => {
  it('narrows Sessions in place instead of navigating into the harness detail route', async () => {
    renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')
    expect(await screen.findByTestId('agent-session-row-sess-claude-code')).toBeDefined()

    fireEvent.click(await harnessTab('codex'))

    // Still the Sessions surface — the scope is not a link.
    expect(screen.getByTestId('page-sessions')).toBeDefined()
    expect(screen.getByTestId('page-title').textContent).toBe('Sessions')
    expect(window.location.pathname).toBe('/')

    // …and narrowed to the chosen harness: the old scope's rows are gone
    // once the narrowed page lands (they stay up while it loads).
    await waitFor(() => expect(screen.queryByTestId('agent-session-row-sess-claude-code')).toBeNull())
    expect(screen.getByTestId('agent-session-row-sess-codex')).toBeDefined()
    expect(screen.getByTestId('agent-session-row-sess-codex-second')).toBeDefined()
  })

  it('scopes Context Doctor findings with the same selector', async () => {
    renderApp()
    await harnessTab('codex')
    expect(doctorProbe().dataset.activeHarness).toBe('all')

    fireEvent.click(await harnessTab('codex'))
    await waitFor(() => expect(doctorProbe().dataset.activeHarness).toBe('codex'))
    expect(window.location.pathname).toBe('/')

    fireEvent.click(await harnessTab('all'))
    await waitFor(() => expect(doctorProbe().dataset.activeHarness).toBe('all'))
  })

  it('keeps the scope while switching between Context Doctor and Sessions', async () => {
    renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')
    fireEvent.click(await harnessTab('codex'))

    fireEvent.click(screen.getByTestId('nav-tab-context-doctor'))
    await waitFor(() => expect(doctorProbe().dataset.activeHarness).toBe('codex'))

    fireEvent.click(screen.getByTestId('nav-tab-sessions'))
    await screen.findByTestId('page-sessions')
    expect(screen.queryByTestId('agent-session-row-sess-claude-code')).toBeNull()
    expect(await screen.findByTestId('agent-session-row-sess-codex')).toBeDefined()

    // The strip still shows the scope it is holding, rather than resetting to All.
    expect((await harnessTab('codex')).getAttribute('aria-pressed')).toBe('true')
  })

  it('marks All Harnesses selected for the all scope', async () => {
    renderApp({ initialPage: 'sessions' })
    expect((await harnessTab('all')).getAttribute('aria-pressed')).toBe('true')
    fireEvent.click(await harnessTab('codex'))
    await waitFor(() => expect((screen.getByTestId('harness-tab-all')).getAttribute('aria-pressed')).toBe('false'))
    expect((screen.getByTestId('harness-tab-codex')).getAttribute('aria-pressed')).toBe('true')
  })

  it('preserves a canonical harness id the catalogue does not recognise', async () => {
    mockedHarnesses.mockResolvedValue([
      ...harnesses,
      harnessSummary('future-harness-v2', 7),
    ])
    serveSessionStore(sessions)
    renderApp({ initialPage: 'sessions' })

    const future = await harnessTab('future-harness-v2')
    // No label for a harness this build has never heard of: the raw id is shown
    // and kept, rather than dropped or renamed into something else.
    expect(future.textContent).toContain('future-harness-v2')

    fireEvent.click(future)
    // The rows on screen are the old scope's until the narrowed page lands
    // (the pager keeps the previous page up while it loads); once it does,
    // nothing from the other harness remains.
    await waitFor(() => expect(screen.queryByTestId('agent-session-row-sess-codex')).toBeNull())
    expect(screen.getByTestId('explorer-empty').textContent).toContain('future-harness-v2')
  })

  it('shows a scoped empty state for a harness with no sessions, never all sessions', async () => {
    serveSessionStore([session("claude-code")])
    renderApp({ initialPage: 'sessions' })

    fireEvent.click(await harnessTab('codex'))
    // `codex` is a harness the sessions vocabulary has no display label for, so
    // the scoped empty state names it by its own canonical id rather than
    // guessing — and never answers with another harness's sessions.
    expect(await screen.findByTestId('explorer-empty')).toHaveProperty('textContent', 'No sessions for codex.')
    expect(screen.queryByTestId('agent-session-row-sess-claude-code')).toBeNull()
  })

  it('offers exactly one harness selector and no second strip inside Sessions', async () => {
    const { container } = renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')
    expect(container.querySelectorAll('[data-testid="harness-selector"]')).toHaveLength(1)
    expect(container.querySelectorAll('[data-testid^="provider-tab-"]')).toHaveLength(0)
  })

  it('drops a session selected under one harness when the scope moves to another', async () => {
    renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')

    fireEvent.click(screen.getByTestId('agent-session-row-sess-claude-code'))
    fireEvent.click(screen.getByTestId('nav-tab-context-doctor'))
    await waitFor(() => expect(doctorProbe().dataset.sessionId).toBe('sess-claude-code'))

    fireEvent.click(await harnessTab('codex'))
    await waitFor(() => expect(doctorProbe().dataset.sessionId).toBe(''))
    expect(doctorProbe().dataset.activeHarness).toBe('codex')
  })

  it('keeps a session Context Doctor chose while the user moves between the two tabs', async () => {
    renderApp()
    await harnessTab('codex')

    // Context Doctor's own session selector reports up to the shell, and the
    // shell holds it across the tab switch rather than resetting per surface.
    fireEvent.click(screen.getByTestId('doctor-pick-session'))
    expect(doctorProbe().dataset.sessionId).toBe('sess-picked-in-doctor')

    fireEvent.click(screen.getByTestId('nav-tab-sessions'))
    await screen.findByTestId('page-sessions')
    fireEvent.click(screen.getByTestId('nav-tab-context-doctor'))
    await waitFor(() => expect(doctorProbe().dataset.sessionId).toBe('sess-picked-in-doctor'))
  })
})

describe('navigation surface', () => {
  it('carries every destination, Compare included, in the one top navigation', async () => {
    const { container } = renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')

    for (const key of ['context-doctor', 'sessions', 'compare', 'quarantine', 'problems']) {
      expect(screen.getByTestId(`nav-tab-${key}`), `${key} is a top tab`).toBeDefined()
    }
    // Compare moved into this row rather than being copied into it: a second
    // copy would put one destination on screen twice, once per surface.
    expect(container.querySelectorAll('[data-testid="nav-tab-compare"]')).toHaveLength(1)
    expect(screen.queryByTestId('nav-rail-compare')).toBeNull()
  })

  it('renders no rail, drawer toggle or backdrop at any width', async () => {
    const { container } = renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')

    // The rail is deleted whole rather than emptied. Below `md` it was an
    // off-canvas drawer, so removing it means the hamburger that opened it, the
    // close control inside it and the backdrop behind it are gone too — a rail
    // that is merely off-screen is still in the DOM and still in the a11y tree.
    expect(container.querySelector('aside')).toBeNull()
    expect(container.querySelector('#dashboard-sidebar')).toBeNull()
    expect(screen.queryByLabelText('Open menu')).toBeNull()
    expect(screen.queryByLabelText('Close menu')).toBeNull()
    expect(container.querySelectorAll('[data-testid^="nav-rail-"]')).toHaveLength(0)

    // Narrow and wide share one DOM: nothing here is a media-query-only twin.
    const classes = [...container.querySelectorAll('*')].map((el) => el.className).join(' ')
    expect(classes).not.toContain('max-md:-translate-x-full')
    expect(classes).not.toContain('max-md:inset-y-0')
  })

  it('gives the main column the space the rail used to take', async () => {
    const { container } = renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')

    // The content is the only thing below the header row now, and it takes the
    // full remaining height of the column. A fixed-width sibling (the rail's
    // `w-60`) would hold the content back again.
    const main = screen.getByTestId('page-sessions').closest('main')
    expect(main, 'the shell renders one main column').not.toBeNull()
    expect(main!.className).toContain('flex-1')
    expect(main!.parentElement!.className).toContain('flex-col')
    // Header, harness scope, main — and nothing else. A fourth child is the
    // wrapper (or the rail) the content used to sit inside.
    expect(main!.parentElement!.children).toHaveLength(3)
    expect(container.querySelectorAll('[class*="w-60"]')).toHaveLength(0)
  })

  it('reaches Compare from its top tab, and offers it exactly once', async () => {
    renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')

    fireEvent.click(screen.getByTestId('nav-tab-compare'))

    expect(await screen.findByTestId('page-compare')).toBeDefined()
    expect(screen.getByTestId('page-title').textContent).toBe('Compare')

    // Exactly one control on screen says Compare: the tab, which is the active
    // one. The rail's second copy is gone rather than left dormant.
    const compareControls = screen.getAllByRole('button', { name: 'Compare' })
    expect(compareControls).toHaveLength(1)
    expect(compareControls[0].getAttribute('data-testid')).toBe('nav-tab-compare')
    expect(screen.queryByTestId('nav-rail-compare')).toBeNull()
  })

  it('keeps the harness scope through a Compare visit, and Compare keeps its own A/B filters', async () => {
    renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')
    fireEvent.click(await harnessTab('codex'))

    fireEvent.click(screen.getByTestId('nav-tab-compare'))
    await screen.findByTestId('page-compare')

    // Compare narrows itself, per side: filtering A must leave B alone, because
    // the two sides answer different questions about different runs.
    const filterA = await screen.findByTestId('compare-run-a-harness-filter')
    const filterB = screen.getByTestId('compare-run-b-harness-filter')
    expect(filterB.querySelectorAll('option')).toHaveLength(3) // All harnesses + 2
    fireEvent.change(filterA, { target: { value: 'codex' } })
    expect((filterA as HTMLSelectElement).value).toBe('codex')
    expect((filterB as HTMLSelectElement).value).toBe('')
    expect(screen.getByTestId('compare-run-a').querySelectorAll('option')).toHaveLength(2) // Select a run + codex
    expect(screen.getByTestId('compare-run-b').querySelectorAll('option')).toHaveLength(3) // unfiltered

    // The shell's own harness scope is untouched by all of that, and still
    // holding when the user comes back to a surface it scopes.
    expect((await harnessTab('codex')).getAttribute('aria-pressed')).toBe('true')
    fireEvent.click(screen.getByTestId('nav-tab-sessions'))
    await screen.findByTestId('page-sessions')
    expect((await harnessTab('codex')).getAttribute('aria-pressed')).toBe('true')
    expect(screen.queryByTestId('agent-session-row-sess-claude-code')).toBeNull()
  })

  it('reaches Sessions from the top navigation rather than a collapsed drawer', async () => {
    renderApp()
    await harnessTab('codex')
    fireEvent.click(screen.getByTestId('nav-tab-sessions'))
    expect(await screen.findByTestId('page-sessions')).toBeDefined()
    expect(screen.queryByTestId('page-context-doctor')).toBeNull()
  })

  it('mounts both operator tools and the theme toggle in the header action group', async () => {
    renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')
    const actions = screen.getByTestId('header-actions')

    // The real controls, in the group: neither tool may be dropped, collapsed
    // to a menu, or moved out of the header to make the narrow layout fit.
    const status = actions.querySelector('[data-testid="dashboard-tools-status-button"]')
    const maintenance = actions.querySelector('[data-testid="dashboard-tools-maintenance-button"]')
    expect(status, 'Status stays in the header action group').not.toBeNull()
    expect(maintenance, 'Maintenance stays in the header action group').not.toBeNull()
    expect(
      actions.querySelector('[aria-label="Switch to dark mode"], [aria-label="Switch to light mode"]'),
    ).not.toBeNull()

    for (const tool of [status, maintenance]) {
      expect(tool!.closest('[hidden]')).toBeNull()
      expect(tool!.getAttribute('aria-hidden')).not.toBe('true')
      // Token match: PI control classes contain `outline-hidden` (outline style).
      expect(tool!.className.split(/\s+/)).not.toContain('hidden')
      expect(tool!.textContent?.trim()).toBe(tool === status ? 'Status' : 'Maintenance')
    }
  })

  it('renders the navigation once, as a row that scrolls sideways below the breakpoint', async () => {
    const { container } = renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')

    // One top navigation in the DOM whatever the viewport: the narrow layout
    // moves it to a second row, it does not add a second strip.
    expect(container.querySelectorAll('[data-testid="nav-tabs"]')).toHaveLength(1)
    expect(container.querySelectorAll('[data-testid="header-actions"]')).toHaveLength(1)

    const nav = screen.getByTestId('nav-tabs')
    expect(nav.className).toContain('max-lg:order-last')
    expect(nav.className).toContain('max-lg:basis-full')
    expect(nav.className).toContain('min-w-0')
    expect(nav.className).toContain('overflow-x-auto')
    expect(nav.className).toContain('lg:order-none')
    expect(nav.className).toContain('lg:basis-auto')

    // Tabs keep their own width inside that row; a squeezed tab wraps onto two
    // lines, which is what the fixed 48px header could not show.
    for (const key of ['context-doctor', 'sessions', 'compare', 'quarantine', 'problems']) {
      const tab = screen.getByTestId(`nav-tab-${key}`)
      expect(tab.className, `${key} tab keeps its width`).toContain('shrink-0')
      expect(tab.className, `${key} tab does not wrap`).toContain('whitespace-nowrap')
    }
  })

  it('leaves the action group uncompressed and unscrolled', async () => {
    renderApp({ initialPage: 'sessions' })
    await harnessTab('codex')
    const actions = screen.getByTestId('header-actions')
    // A group that can shrink splits Status and Maintenance onto two lines; a
    // group that scrolls puts them past the edge of a 375px screen.
    expect(actions.className).toContain('shrink-0')
    expect(actions.className).not.toContain('overflow')
  })

  it('hands Context Doctor the scope and spine callbacks', async () => {
    renderApp()
    await harnessTab('codex')

    // Shell owns the call site: controlled scope plus spine navigation.
    const probe = doctorProbe()
    expect(probe.dataset.sessionChange).toBe('present')
    expect(probe.dataset.selectRun).toBe('present')
    expect(probe.dataset.selectFinding).toBe('present')
    expect(probe.dataset.selectTurn).toBe('present')
  })
})

describe('session deep links consume the bounded summary route', () => {
  /**
   * The bounded shape GET /api/kyber/session/:id/summary serves: the ten
   * identity-and-summary keys, no lineage, no payload. The ancestry consumer
   * needs nothing more — and the detail payload (up to 15.3 MB for one
   * session) never reaches it. The stored label is blank on purpose: the
   * sessions list applies a formatSessionTitle fallback for that, but the
   * ancestry path needs identity fields only, so the stack must resolve
   * either way.
   */
  const summaryBody = () => ({
    session_id: 'sess-codex-1',
    harness: 'codex',
    label: '',
    is_subagent: false,
    parent_session: null,
    agent_name: null,
    started: '2026-03-01T12:00:00.000Z',
    ended: '2026-03-02T12:00:00.000Z',
    summary: {},
    problems_count: 0,
  })

  it('requests the bounded summary route instead of the full session payload', async () => {
    // The module mock above replaces fetchKyberSession for the shell tests,
    // so the real consumer is reached past it to pin the request URL.
    const actual = await vi.importActual<typeof import('@/lib/kyberApi')>('@/lib/kyberApi')
    const fetchMock = vi.fn(async (_url: string) => new Response(JSON.stringify(summaryBody()), {
      status: 200, headers: { 'Content-Type': 'application/json' },
    }))
    vi.stubGlobal('fetch', fetchMock)
    try {
      await actual.fetchKyberSession('sess-codex-1')
    } finally {
      vi.unstubAllGlobals()
    }
    expect(fetchMock).toHaveBeenCalledTimes(1)
    expect(fetchMock.mock.calls[0]?.[0]).toBe('/api/kyber/session/sess-codex-1/summary')
  })

  it('resolves a session deep link to doctor → harness → execution, with no run level', async () => {
    window.history.replaceState(null, '', '/')
    mockedSession.mockResolvedValue(summaryBody() as Awaited<ReturnType<typeof fetchKyberSession>>)
    renderApp({ initialPath: '/session/sess-codex-1' })
    await waitFor(() => {
      const state = window.history.state as { stack?: Array<{ level: string }> } | null
      expect(state?.stack?.map((node) => node.level)).toEqual(['context-doctor', 'harness', 'execution'])
    })
    const stack = (window.history.state as { stack: Array<Record<string, unknown>> }).stack
    expect(stack).toHaveLength(3)
    expect(stack[1]).toMatchObject({ level: 'harness', harnessId: 'codex' })
    expect(stack[2]).toMatchObject({ level: 'execution', executionId: 'sess-codex-1', harnessId: 'codex' })
    // The bounded shape carries no lineage: a run level here would be a
    // behavior change disguised as a fix, not the missing link restored.
    expect(stack.some((node) => node.level === 'run')).toBe(false)
  })

  it('reads the one turn it displays from the per-turn route, never the session payload', async () => {
    // fetchKyberSessionTurns is TurnDetail's inspector feed, not the ancestry
    // consumer: the page displays one turn, so it asks for that turn alone.
    // The whole-list fallback (no turn index) is retired, so no caller can
    // reach the session payload through this export. The module mock above
    // leaves this export real, so the static import reaches the true consumer.
    const section = {
      sessionId: 'sess-codex-1',
      turnIndex: 1,
      turn: { index: 1, input: 900 },
      context: null,
    }
    const fetchMock = vi.fn(async (_url: string) => new Response(JSON.stringify(section), {
      status: 200, headers: { 'Content-Type': 'application/json' },
    }))
    vi.stubGlobal('fetch', fetchMock)
    let row: unknown
    try {
      row = await fetchKyberSessionTurns('sess-codex-1', 1)
    } finally {
      vi.unstubAllGlobals()
    }
    expect(fetchMock).toHaveBeenCalledTimes(1)
    expect(fetchMock.mock.calls[0]?.[0]).toBe('/api/kyber/session/sess-codex-1/turn/1')
    expect(row).toEqual({ index: 1, input: 900 })
  })
})