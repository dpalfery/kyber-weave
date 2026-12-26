import type * as React from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'

export function createTestQueryClient(): QueryClient {
  return new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
}

export function renderStaticWithQuery(ui: React.ReactElement): string {
  return renderToStaticMarkup(
    <QueryClientProvider client={createTestQueryClient()}>{ui}</QueryClientProvider>,
  )
}
