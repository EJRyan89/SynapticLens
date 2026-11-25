import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'

import { ListButton } from '../shared/ui/index.js'

describe('ListButton', () => {
  /**
   * The distinction the primitive exists to preserve: an *action* row is not an unselected *selectable* row.
   *
   * Defaulting `selected` to `false` would emit `aria-pressed="false"` on every action button, announcing a
   * toggle that is off where there is no toggle at all. `TimingPanel`'s outlier rows are the case — they open a
   * message, they are never "on". Omitted must mean absent, not false.
   */
  it('emits no aria-pressed at all when selected is not given', () => {
    render(<ListButton>Open</ListButton>)

    expect(screen.getByRole('button', { name: 'Open' })).not.toHaveAttribute('aria-pressed')
  })

  it.each([
    [true, 'true'],
    [false, 'false'],
  ])('reports selected=%s as aria-pressed=%s', (selected, expected) => {
    render(<ListButton selected={selected}>Device</ListButton>)

    expect(screen.getByRole('button', { name: 'Device' })).toHaveAttribute('aria-pressed', expected)
  })

  /**
   * The selected surface is a token so the contrast gate can see it. As an alpha blend it could not: the gate
   * reads `--name: #hex` declarations, and `bg-accent/15` left a DevicePanel row's muted count at 4.31:1 and
   * its "non-conforming" badge at 4.11:1 in dark, with nothing able to report it.
   */
  it('paints the selected surface from a token rather than an alpha blend', () => {
    render(<ListButton selected>Device</ListButton>)
    const button = screen.getByRole('button', { name: 'Device' })

    expect(button.className).toContain('bg-surface-selected')
    expect(button.className).not.toMatch(/bg-accent\//)
    // The accent rail is what distinguishes it from hover; a ratio provably cannot at AA.
    expect(button.className).toContain('border-accent')
    expect(button.className).not.toContain('hover:bg-surface2')
  })

  /**
   * Everything else rides through the spread, which is how the call sites keep their test ids and titles. A
   * primitive that swallowed them would break the strip and outlier locators rather than the styling.
   */
  it('passes arbitrary button attributes through to the DOM', () => {
    const onClick = vi.fn()
    render(
      <ListButton data-testid="open-message-3" title="Open message #3" onClick={onClick}>
        #3
      </ListButton>,
    )

    const button = screen.getByTestId('open-message-3')
    expect(button).toHaveAttribute('title', 'Open message #3')
    expect(button).toHaveAttribute('type', 'button')
    fireEvent.click(button)
    expect(onClick).toHaveBeenCalledOnce()
  })

  it('renders both variants', () => {
    const { rerender } = render(<ListButton variant="chip">#0</ListButton>)
    expect(screen.getByRole('button', { name: '#0' })).toBeInTheDocument()

    rerender(<ListButton variant="row">Row</ListButton>)
    expect(screen.getByRole('button', { name: 'Row' })).toBeInTheDocument()
  })
})
