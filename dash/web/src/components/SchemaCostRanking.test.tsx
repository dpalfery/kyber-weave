import { describe, it, expect, vi } from 'vitest'
import * as React from 'react'
import { renderToStaticMarkup } from 'react-dom/server'

import {
  SchemaCostRanking,
  type SchemaCostAnalysis,
  type RankedTool,
} from './SchemaCostRanking.js'
import type { PagedWindow } from './session/types.js'

/**
 * The ranking's props as the tools section feeds them: the page's rows plus the
 * aggregate the engine priced over every row before paging, and the window the
 * page came in under. Declared as an intersection so the fixtures stay
 * structural against the component's own props.
 */
type SectionRankingProps = React.ComponentProps<typeof SchemaCostRanking> & {
  aggregate?: {
    maxCost: number | null
    unusedCount: number
    offeredCount: number | null
    unusedRange: { tokenResidencies: number; floor: number; ceiling: number; currency?: string } | null
    byServer: Record<string, number> | Map<string, number>
  }
  pager?: PagedWindow
}

const reactInternals = (
  React as unknown as {
    __CLIENT_INTERNALS_DO_NOT_USE_OR_WARN_USERS_THEY_CANNOT_UPGRADE?: {
      H?: unknown
    }
  }
).__CLIENT_INTERNALS_DO_NOT_USE_OR_WARN_USERS_THEY_CANNOT_UPGRADE

if (reactInternals) {
  reactInternals.H = {
    useState: <T,>(v: T | (() => T)) => [typeof v === 'function' ? (v as () => T)() : v, () => {}],
    useMemo: <T,>(fn: () => T) => fn(),
    useCallback: <T,>(fn: T) => fn,
    useRef: <T,>(v: T) => ({ current: v }),
    useEffect: () => {},
    useLayoutEffect: () => {},
    useId: () => 'test-id',
  }
}

function renderHtml(element: React.ReactElement | null | undefined): string {
  if (element === null || element === undefined) return ''
  return renderToStaticMarkup(element)
}

function findElementByTestId(node: unknown, testId: string): React.ReactElement<Record<string, unknown>> | null {
  if (node === null || node === undefined) return null
  if (Array.isArray(node)) {
    for (const child of node) {
      const found = findElementByTestId(child, testId)
      if (found) return found
    }
    return null
  }
  if (React.isValidElement(node)) {
    const props = node.props as Record<string, unknown>
    if (props && props['data-testid'] === testId) {
      return node as React.ReactElement<Record<string, unknown>>
    }
    const type = node.type as unknown
    if (typeof type === 'function') {
      try {
        const rendered = (type as (p: unknown) => unknown)(node.props)
        const found = findElementByTestId(rendered, testId)
        if (found) return found
      } catch {
        // ignore
      }
    }
    if (props && props.children) {
      const found = findElementByTestId(props.children, testId)
      if (found) return found
    }
  }
  return null
}

const ranked: RankedTool[] = [
  { name: 'write_file', server: 'fs', cost: 6000, invoked: true },
  { name: 'mcp_git_status', server: 'git', cost: 4500, invoked: false },
  { name: 'read_file', cost: 3500, invoked: true },
]

const measurable: SchemaCostAnalysis = {
  measurable: true,
  ranked,
  neverInvoked: [ranked[1]!],
  byServer: { git: 4500, fs: 6000 },
  unusedRange: { tokenResidencies: 4500, floor: 0, ceiling: 4500 },
  turns: 5,
}

describe('SchemaCostRanking', () => {
  it('renders tools in descending resident-cost order', () => {
    const html = renderHtml(<SchemaCostRanking schema={measurable} />)
    const writeIdx = html.indexOf('write_file')
    const gitIdx = html.indexOf('mcp_git_status')
    const readIdx = html.indexOf('read_file')
    expect(writeIdx).toBeGreaterThan(-1)
    expect(gitIdx).toBeGreaterThan(-1)
    expect(readIdx).toBeGreaterThan(-1)
    expect(writeIdx).toBeLessThan(gitIdx)
    expect(gitIdx).toBeLessThan(readIdx)
  })

  it('marks never-invoked tools as distinct from invoked ones', () => {
    const html = renderHtml(<SchemaCostRanking schema={measurable} />)
    expect(html).toContain('data-testid="tool-row-mcp_git_status"')
    expect(html).toContain('data-never-invoked="true"')
    expect(html).toContain('0 calls')
    expect(html).toContain('never called')
    expect(html).toContain('bg-amber-500/10')

    const invokedRow = html.slice(html.indexOf('data-testid="tool-row-write_file"'), html.indexOf('data-testid="tool-row-mcp_git_status"'))
    expect(invokedRow).toContain('data-never-invoked="false"')
    expect(invokedRow).not.toContain('never called')
  })

  it('rolls up resident cost per MCP server from byServer', () => {
    const html = renderHtml(<SchemaCostRanking schema={measurable} />)
    expect(html).toContain('data-testid="schema-server-rollup"')
    expect(html).toContain('data-testid="schema-server-fs"')
    expect(html).toContain('data-testid="schema-server-git"')
    expect(html).toContain('fs')
    expect(html).toContain('git')
    expect(html).toContain('6.0K')
    expect(html).toContain('4.5K')
  })

  it('groups tools with no server as Built-in and does not guess a server from the name', () => {
    const schema: SchemaCostAnalysis = {
      measurable: true,
      ranked: [
        { name: 'context7__query', cost: 8000, invoked: false },
        { name: 'search', server: 'codegraph', cost: 3000, invoked: true },
        { name: 'Read', cost: 1000, invoked: true },
      ],
      neverInvoked: [{ name: 'context7__query', cost: 8000, invoked: false }],
      byServer: { codegraph: 3000 },
      unusedRange: { tokenResidencies: 8000, floor: 0, ceiling: 8000 },
      turns: 4,
    }
    const html = renderHtml(<SchemaCostRanking schema={schema} />)

    expect(html).toContain('data-testid="schema-server-builtin"')
    expect(html).toContain('Built-in')
    expect(html).toContain('data-testid="schema-server-codegraph"')
    expect(html).not.toContain('data-testid="schema-server-context7"')
    expect(html).not.toContain('data-testid="schema-server-context7__query"')

    const builtinBlock = html.slice(
      html.indexOf('data-testid="schema-server-builtin"'),
      html.indexOf('data-testid="schema-unused-range"'),
    )
    expect(builtinBlock).toContain('9.0K')
  })

  it('renders unused cost as a floor-to-ceiling range of token residencies when there is no currency', () => {
    const html = renderHtml(<SchemaCostRanking schema={measurable} />)
    expect(html).toContain('data-testid="schema-unused-range"')
    expect(html).toContain('token residencies')
    expect(html).toMatch(/0\s+–\s+4\.5K/)
    expect(html).not.toContain('$')
  })

  it('renders unused cost as a priced range when currency is present, still never as a single figure', () => {
    const priced: SchemaCostAnalysis = {
      ...measurable,
      unusedRange: { tokenResidencies: 4500, floor: 0.03, ceiling: 0.12, currency: 'USD' },
    }
    const html = renderHtml(<SchemaCostRanking schema={priced} />)
    expect(html).toContain('data-testid="schema-unused-range"')
    expect(html).toMatch(/\$0\.03\s+–\s+\$0\.12/)
    expect(html).not.toContain('token residencies')
  })

  it('renders a not-measurable card instead of an empty ranking when definitions were not exported', () => {
    const html = renderHtml(
      <SchemaCostRanking schema={{ measurable: false, invocationCount: 368 }} />,
    )
    expect(html).toContain('data-testid="schema-cost-not-measurable"')
    expect(html).toContain('Not Measurable')
    expect(html).toContain('368')
    expect(html).toContain('exported no tool definitions')
    expect(html).not.toContain('data-testid="tools-ranking-table"')
    expect(html).not.toContain('data-testid="schema-server-rollup"')
    expect(html).not.toContain('No tools recorded for this session.')
  })

  it('uses the payload tools array when schema.ranked was not serialised', () => {
    const schema: SchemaCostAnalysis = {
      measurable: true,
      neverInvoked: [{ name: 'dead', server: 'git', cost: 2000, invoked: false }],
      byServer: { git: 2000, fs: 5000 },
      unusedRange: { tokenResidencies: 2000, floor: 0, ceiling: 2000 },
      turns: 3,
    }
    const html = renderHtml(
      <SchemaCostRanking
        schema={schema}
        tools={[
          { name: 'write', server: 'fs', total_schema_cost: 5000, invoked: true },
          { name: 'dead', server: 'git', total_schema_cost: 2000, invoked: false },
        ]}
      />,
    )
    expect(html.indexOf('write')).toBeLessThan(html.indexOf('dead'))
    expect(html).toContain('1 of 2 offered tools were never invoked')
    expect(html).toContain('2.0K')
  })

  it('forwards the original tool row on click so the session drawer still opens', () => {
    const onSelect = vi.fn()
    const tools = [
      { name: 'read_file', server: 'builtin', invocations: 5, total_schema_cost: 3500, invoked: true },
    ]
    const tree = SchemaCostRanking({
      schema: {
        measurable: true,
        ranked: [{ name: 'read_file', server: 'builtin', cost: 3500, invoked: true }],
        neverInvoked: [],
        byServer: { builtin: 3500 },
        unusedRange: { tokenResidencies: 0, floor: 0, ceiling: 0 },
        turns: 5,
      },
      tools,
      onSelectTool: onSelect,
    })
    const row = findElementByTestId(tree, 'tool-row-read_file')
    expect(row).not.toBeNull()
    expect(row?.props.onClick).toBeTypeOf('function')
    ;(row?.props.onClick as () => void)()
    expect(onSelect).toHaveBeenCalledWith(expect.objectContaining({ name: 'read_file', invocations: 5 }))
  })
})

describe('SchemaCostRanking: per-tool schema token count', () => {
  it('shows the tool name and its schema tokens per turn in the grid', () => {
    const html = renderHtml(
      <SchemaCostRanking
        tools={[{ name: 'Bash', total_schema_cost: 5000, schema_tokens: 250, turns_resident: 20, invocations: 3 }]}
      />,
    )
    expect(html).toContain('Bash')
    expect(html).toContain('data-testid="tool-schema-tokens-Bash"')
    expect(html).toContain('250 tok')
    expect(html).toContain('20 turns')
  })
})

describe('SchemaCostRanking: on the section page and its aggregate', () => {
  // The tools route answers one page of rows with an aggregate the engine
  // priced over every row before paging. Page two is held back in every test
  // here: the whole-ranking figures must be right with only page one loaded.
  const pageRows = [
    { name: 'small', server: null, invocations: 2, total_schema_cost: 300, invoked: true, in_definitions: true, is_mcp: false },
    { name: 'big', server: null, invocations: 1, total_schema_cost: 500, invoked: true, in_definitions: true, is_mcp: false },
  ]

  const wholeRanking: SectionRankingProps['aggregate'] = {
    maxCost: 5000,
    unusedCount: 5,
    offeredCount: 40,
    unusedRange: { tokenResidencies: 7500, floor: 0.03, ceiling: 0.12, currency: 'USD' },
    byServer: { git: 4500, fs: 6000 },
  }

  it('scales every bar from the aggregate maxCost, not from the page rows', () => {
    // The page's largest resident cost is 500; the whole ranking's is 5000.
    // A bar filled to 100% would claim `big` is the most expensive tool the
    // session offered — a claim page two can only contradict.
    const props: SectionRankingProps = { tools: pageRows, aggregate: wholeRanking }
    const html = renderHtml(<SchemaCostRanking {...props} />)
    const bigRow = html.slice(
      html.indexOf('data-testid="tool-row-big"'),
      html.indexOf('data-testid="schema-server-rollup"'),
    )
    expect(bigRow).toContain('data-testid="schema-tool-bar-big"')
    expect(bigRow).toContain('width:10%')
    expect(bigRow).not.toContain('width:100%')
  })

  it('keeps the page-derived scale when no aggregate has been served', () => {
    const html = renderHtml(<SchemaCostRanking tools={pageRows} />)
    expect(html).toContain('width:100%')
  })

  it('heads the ranking with the whole-ranking counts from the aggregate and summary, not the page rows', () => {
    const props: SectionRankingProps = { tools: pageRows, aggregate: wholeRanking }
    const html = renderHtml(<SchemaCostRanking {...props} />)
    expect(html).toContain('5 of 40 offered tools were never invoked')
    expect(html).not.toContain('0 of 2')
  })

  it('builds the server rollup from the aggregate byServer even when the page rows name none of it', () => {
    const props: SectionRankingProps = { tools: pageRows, aggregate: wholeRanking }
    const html = renderHtml(<SchemaCostRanking {...props} />)
    expect(html).toContain('data-testid="schema-server-git"')
    expect(html).toContain('data-testid="schema-server-fs"')
    expect(html).toContain('4.5K')
    expect(html).toContain('6.0K')
  })

  it('takes the unused-schema waste range from the aggregate', () => {
    const props: SectionRankingProps = { tools: pageRows, aggregate: wholeRanking }
    const html = renderHtml(<SchemaCostRanking {...props} />)
    expect(html).toContain('data-testid="schema-unused-range"')
    expect(html).toMatch(/\$0\.03\s+–\s+\$0\.12/)
  })

  it('hides the waste range and states the cost not measurable when the aggregate priced none', () => {
    const props: SectionRankingProps = { tools: pageRows, aggregate: { ...wholeRanking, unusedRange: null } }
    const html = renderHtml(<SchemaCostRanking {...props} />)
    expect(html).not.toContain('data-testid="schema-unused-range"')
    expect(html).toContain('not measurable')
  })

  it('preserves server-provided tools order without client-side re-sorting', () => {
    const html = renderHtml(
      <SchemaCostRanking
        tools={[
          { name: 'alpha_low', server: 'fs', total_schema_cost: 100, invoked: true },
          { name: 'zeta_high', server: 'git', total_schema_cost: 900, invoked: false },
          { name: 'unmeasured_mid', server: 'fs', total_schema_cost: null, invoked: true },
        ]}
      />,
    )
    const alphaIdx = html.indexOf('data-testid="tool-row-alpha_low"')
    const zetaIdx = html.indexOf('data-testid="tool-row-zeta_high"')
    const unmeasuredIdx = html.indexOf('data-testid="tool-row-unmeasured_mid"')
    expect(alphaIdx).toBeGreaterThan(-1)
    expect(zetaIdx).toBeGreaterThan(-1)
    expect(unmeasuredIdx).toBeGreaterThan(-1)
    expect(alphaIdx).toBeLessThan(zetaIdx)
    expect(zetaIdx).toBeLessThan(unmeasuredIdx)
  })

  it('pages the ranking at 25 rows and reports the page the viewer turned to', () => {
    const onPageChange = vi.fn()
    const props: SectionRankingProps = {
      tools: pageRows,
      aggregate: wholeRanking,
      pager: { page: 1, total: 30, limit: 25, onPageChange },
    }
    const tree = SchemaCostRanking(props)
    const pager = findElementByTestId(tree, 'list-pager')
    expect(pager).not.toBeNull()
    const next = findElementByTestId(tree, 'pager-next')
    expect(next).not.toBeNull()
    ;(next?.props.onClick as () => void)()
    expect(onPageChange).toHaveBeenCalledWith(2)
  })

  it('forwards page-size and sort-order controls even on a single non-empty page', () => {
    const onLimitChange = vi.fn()
    const onOrderChange = vi.fn()
    const props: SectionRankingProps = {
      tools: pageRows,
      aggregate: wholeRanking,
      pager: {
        page: 1,
        total: 2,
        limit: 25,
        limitOptions: [25, 50, 100],
        onLimitChange,
        order: 'desc',
        onOrderChange,
        onPageChange: () => {},
      },
    }
    const tree = SchemaCostRanking(props)
    expect(findElementByTestId(tree, 'list-pager')).not.toBeNull()
    expect(findElementByTestId(tree, 'pager-next')).toBeNull()
    expect(findElementByTestId(tree, 'pager-prev')).toBeNull()

    const limitSelect = findElementByTestId(tree, 'pager-limit')
    expect(limitSelect).not.toBeNull()
    ;(limitSelect?.props.onChange as (e: { target: { value: string } }) => void)({ target: { value: '50' } })
    ;(limitSelect?.props.onChange as (e: { target: { value: string } }) => void)({ target: { value: '100' } })
    expect(onLimitChange.mock.calls).toEqual([[50], [100]])

    const orderButton = findElementByTestId(tree, 'pager-order')
    expect(orderButton).not.toBeNull()
    expect(orderButton?.props.children).toBe('Newest first')
    ;(orderButton?.props.onClick as () => void)()
    expect(onOrderChange).toHaveBeenCalledWith('asc')

    const ascTree = SchemaCostRanking({
      ...props,
      pager: { ...props.pager!, order: 'asc' },
    })
    const ascButton = findElementByTestId(ascTree, 'pager-order')
    expect(ascButton?.props.children).toBe('Oldest first')
    ;(ascButton?.props.onClick as () => void)()
    expect(onOrderChange).toHaveBeenCalledWith('desc')
  })

  it('hides the pager cleanly when total is 0 or tools are empty', () => {
    const emptyHtml = renderHtml(
      <SchemaCostRanking
        tools={[]}
        pager={{
          page: 1,
          total: 0,
          limit: 25,
          limitOptions: [25, 50, 100],
          onLimitChange: () => {},
          order: 'desc',
          onOrderChange: () => {},
          onPageChange: () => {},
        }}
      />,
    )
    expect(emptyHtml).not.toContain('data-testid="list-pager"')
  })
})
