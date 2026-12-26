import { render } from '@testing-library/react'
import { QueryClientProvider } from '@tanstack/react-query'

import { DashboardTools } from '../components/maintenance/DashboardTools.js'
import { createTestQueryClient } from './queryClient.js'

export function renderDashboardTools(): ReturnType<typeof render> {
  return render(
    <QueryClientProvider client={createTestQueryClient()}>
      <DashboardTools />
    </QueryClientProvider>,
  )
}
