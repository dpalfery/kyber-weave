import { describe, expect, it } from 'vitest'
import * as React from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { QueryClientProvider } from '@tanstack/react-query'

import { AgentSessionRow, ContextExplorer, scopeOf } from '../ContextExplorer.js'
import { KYBER_SESSIONS_PAGE_LIMIT, type KyberPage, type KyberSessionSummary } from '../../lib/kyberApi.js'
import { createTestQueryClient } from '../../test-utils/queryClient.js'

function renderHtml(element: React.ReactElement): string {
  return renderToStaticMarkup(element)
}

/** One page as `GET /api/kyber/sessions` answers it: the rows plus their window. */
function sessionsPageEnvelope(rows: KyberSessionSummary[]): KyberPage<KyberSessionSummary> {
  return { entries: rows, data: rows, total: rows.length, page: 1, limit: KYBER_SESSIONS_PAGE_LIMIT }
}

const claudeSession: KyberSessionSummary = {
  session_id: 'sess-claude-canonical',
  harness: 'claude-code',
  label: 'Canonical Claude session',
  started: '2026-03-01T12:00:00.000Z',
  turn_count: 3,
  cost_usd: 0.185,
}

describe('ContextExplorer Claude Code canonical-session integration', () => {
  // `all` is the shell's unscoped spelling; `agent-all` is the legacy one. Both
  // reach the same inventory, because the harness scope lives in the shell now.
  it.each(['all', 'agent-all', 'claude-code'])('renders Claude Code in %s and expands AgentSessionDashboard', (activeHarness) => {
    const queryClient = createTestQueryClient()
    // The explorer reads the paged route, keyed by the resolved harness scope
    // (`agent-all` and `all` both resolve to `all`), the committed search text
    // and the page.
    queryClient.setQueryData(
      ['kyber-sessions', scopeOf(activeHarness), '', 1],
      sessionsPageEnvelope([claudeSession]),
    )
    queryClient.setQueryData(['kyber-session', claudeSession.session_id], {
      id: claudeSession.session_id,
      session_id: claudeSession.session_id,
      harness: claudeSession.harness,
      label: claudeSession.label,
      summary: { turn_count: 3, cost: { usd: 0.185, basis: 'published_rates', status: 'ok' } },
      turns: [],
      tools: [],
      timeline: [],
    })

    const explorerHtml = renderHtml(
      <QueryClientProvider client={queryClient}>
        <ContextExplorer activeHarness={activeHarness} />
      </QueryClientProvider>,
    )
    expect(explorerHtml).toContain('data-testid="agent-session-row-sess-claude-canonical"')
    expect(explorerHtml).toContain('Canonical Claude session')
    // The one harness selector belongs to the shell, so the explorer must not
    // mint a second strip of its own over the same paged sessions cache.
    expect(explorerHtml).not.toMatch(/data-testid="provider-tab-/)

    const expandedHtml = renderHtml(
      <QueryClientProvider client={queryClient}>
        <AgentSessionRow s={claudeSession} open onToggle={() => {}} onSelectSession={() => {}} />
      </QueryClientProvider>,
    )
    expect(expandedHtml).toContain('data-testid="agent-session-dashboard"')
    expect(expandedHtml).not.toContain('data-testid="tree-table"')
  })
})
