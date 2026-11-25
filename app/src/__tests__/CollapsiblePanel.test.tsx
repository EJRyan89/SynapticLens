import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect } from 'vitest'
import { CollapsiblePanel } from '../shared/ui/CollapsiblePanel.jsx'

const toggle = () => screen.getByRole('button', { name: 'Config' })

describe('CollapsiblePanel', () => {
  it('shows its body and reports expanded by default', () => {
    render(
      <CollapsiblePanel title="Config">
        <div>body</div>
      </CollapsiblePanel>,
    )
    expect(screen.getByText('body')).toBeInTheDocument()
    expect(toggle()).toHaveAttribute('aria-expanded', 'true')
  })

  it('hides its body when defaultCollapsed', () => {
    render(
      <CollapsiblePanel title="Config" defaultCollapsed>
        <div>body</div>
      </CollapsiblePanel>,
    )
    expect(screen.queryByText('body')).not.toBeInTheDocument()
    expect(toggle()).toHaveAttribute('aria-expanded', 'false')
  })

  it('toggles the body on header click', () => {
    render(
      <CollapsiblePanel title="Config">
        <div>body</div>
      </CollapsiblePanel>,
    )
    fireEvent.click(toggle())
    expect(screen.queryByText('body')).not.toBeInTheDocument()
    fireEvent.click(toggle())
    expect(screen.getByText('body')).toBeInTheDocument()
  })

  it('follows a changing default until the user interacts', () => {
    const { rerender } = render(
      <CollapsiblePanel title="Config" defaultCollapsed={false}>
        <div>body</div>
      </CollapsiblePanel>,
    )
    expect(screen.getByText('body')).toBeInTheDocument()
    rerender(
      <CollapsiblePanel title="Config" defaultCollapsed={true}>
        <div>body</div>
      </CollapsiblePanel>,
    )
    expect(screen.queryByText('body')).not.toBeInTheDocument()
  })

  it("keeps the user's choice once they toggle, even if the default flips", () => {
    const { rerender } = render(
      <CollapsiblePanel title="Config" defaultCollapsed>
        <div>body</div>
      </CollapsiblePanel>,
    )
    fireEvent.click(toggle()) // user expands a default-collapsed panel
    expect(screen.getByText('body')).toBeInTheDocument()
    rerender(
      <CollapsiblePanel title="Config" defaultCollapsed>
        <div>body</div>
      </CollapsiblePanel>,
    )
    expect(screen.getByText('body')).toBeInTheDocument() // still expanded — user wins
  })
})
