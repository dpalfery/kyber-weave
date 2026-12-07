// @vitest-environment happy-dom
// The turn page's skills panel lays out the turn content route's `skills` entry
// exactly as served: names, a plain "none on this turn" for a measured-empty
// side, the served reason for a not-measurable side or entry, and nothing at all
// when the route served no entry. The browser never counts, sorts or infers.
import { afterEach, describe, expect, it } from 'vitest'
import { cleanup, render, screen, within } from '@testing-library/react'

import { TurnSkillsPanel } from './TurnSkillsPanel.js'

afterEach(() => {
  cleanup()
})

describe('TurnSkillsPanel', () => {
  it('renders measured listed and invoked names', () => {
    render(<TurnSkillsPanel skills={{ listed: [{ name: 'docs' }, { name: 'review' }], invoked: ['docs'] }} />)

    const panel = screen.getByTestId('turn-skills-panel')
    expect(within(panel).getByTestId('turn-skill-listed-docs')).toBeTruthy()
    expect(within(panel).getByTestId('turn-skill-listed-review')).toBeTruthy()
    expect(within(panel).getByTestId('turn-skill-invoked-docs')).toBeTruthy()
    expect(within(panel).queryByTestId('turn-skill-invoked-review')).toBeNull()
  })

  it('states a measured-empty side as none on this turn, not as not measurable', () => {
    render(<TurnSkillsPanel skills={{ listed: [], invoked: [] }} />)

    const panel = screen.getByTestId('turn-skills-panel')
    expect(within(panel).getByTestId('turn-skills-listed-none').textContent).toContain('none on this turn')
    expect(within(panel).getByTestId('turn-skills-invoked-none').textContent).toContain('none on this turn')
    expect(panel.textContent).not.toMatch(/not measurable/i)
  })

  it('shows the served reason when the whole entry is not measurable', () => {
    render(
      <TurnSkillsPanel
        skills={{ availability: 'not_measurable', reason: 'The session stored no skill listing and no skill invocation.' }}
      />,
    )

    const panel = screen.getByTestId('turn-skills-panel')
    expect(panel.textContent).toContain('The session stored no skill listing and no skill invocation.')
    expect(panel.textContent).toMatch(/not measurable/i)
  })

  it('shows the served reason for a not-measurable side beside the measured one', () => {
    render(
      <TurnSkillsPanel
        skills={{
          listed: [{ name: 'docs' }],
          invoked: { availability: 'not_measurable', reason: 'A skill invocation sits on a record that is not a projected turn.' },
        }}
      />,
    )

    const panel = screen.getByTestId('turn-skills-panel')
    expect(within(panel).getByTestId('turn-skill-listed-docs')).toBeTruthy()
    expect(panel.textContent).toContain('A skill invocation sits on a record that is not a projected turn.')
  })

  it('renders nothing when the route served no entry', () => {
    const { container } = render(<TurnSkillsPanel skills={undefined} />)
    expect(container.querySelector('[data-testid="turn-skills-panel"]')).toBeNull()
  })
})
