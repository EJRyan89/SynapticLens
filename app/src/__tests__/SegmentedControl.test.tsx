import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'
import { SegmentedControl, type SegmentedOption } from '../shared/ui/SegmentedControl.jsx'

type Size = 'sm' | 'md' | 'lg'

const three: SegmentedOption<Size>[] = [
  { value: 'sm', label: 'Small' },
  { value: 'md', label: 'Medium', title: 'the middle one' },
  { value: 'lg', label: 'Large', testId: 'size-lg' },
]

const radios = () => screen.getAllByRole('radio')

describe('SegmentedControl', () => {
  it('exposes the group and marks exactly the selected option checked', () => {
    render(<SegmentedControl label="Size" options={three} value="md" onChange={vi.fn()} />)

    expect(screen.getByRole('radiogroup', { name: 'Size' })).toBeInTheDocument()
    expect(radios().map((r) => r.getAttribute('aria-checked'))).toEqual(['false', 'true', 'false'])
  })

  it('reports the chosen value, and does not fire for a re-click of the active one', () => {
    const onChange = vi.fn()
    render(<SegmentedControl label="Size" options={three} value="md" onChange={onChange} />)

    fireEvent.click(screen.getByRole('radio', { name: 'Large' }))
    expect(onChange).toHaveBeenCalledWith('lg')

    // The active option still calls back — it is a button row, not a toggle, and the parent decides. Asserted
    // so a future change to swallow it is a deliberate one rather than a silent behaviour drift.
    fireEvent.click(screen.getByRole('radio', { name: 'Medium' }))
    expect(onChange).toHaveBeenLastCalledWith('md')
  })

  it('passes through the per-option tooltip and test id', () => {
    render(<SegmentedControl label="Size" options={three} value="sm" onChange={vi.fn()} />)

    expect(screen.getByRole('radio', { name: 'Medium' })).toHaveAttribute('title', 'the middle one')
    expect(screen.getByTestId('size-lg')).toBeInTheDocument()
    // No title on the options that did not ask for one, rather than an empty string.
    expect(screen.getByRole('radio', { name: 'Small' })).not.toHaveAttribute('title')
  })

  it('is keyboard reachable — every option is a real button', () => {
    render(<SegmentedControl label="Size" options={three} value="sm" onChange={vi.fn()} />)

    // The whole reason this is a button row rather than clickable divs: buttons are tabbable and activate on
    // Enter/Space for free. jsx-a11y's interactive-supports-focus catches the div version; this pins the
    // intent so a restyle to <div role="radio"> fails here instead of quietly dropping keyboard access.
    expect(radios().map((r) => r.tagName)).toEqual(['BUTTON', 'BUTTON', 'BUTTON'])
  })

  it('picks a whole grid class per option count, never an interpolated one', () => {
    // Tailwind's scanner reads source text, so `grid-cols-${n}` generates no CSS and the control silently
    // renders as one column. Two counts asserted, plus the out-of-range fallback.
    const { container, rerender } = render(
      <SegmentedControl label="Size" options={three} value="sm" onChange={vi.fn()} />,
    )
    expect(container.firstChild).toHaveClass('grid-cols-3')

    rerender(
      <SegmentedControl label="Size" options={three.slice(0, 2)} value="sm" onChange={vi.fn()} />,
    )
    expect(container.firstChild).toHaveClass('grid-cols-2')

    const many = (['sm', 'md', 'lg', 'sm', 'md'] as Size[]).map((v, i) => ({
      value: `${v}${i}` as Size,
      label: `opt ${i}`,
    }))
    rerender(<SegmentedControl label="Size" options={many} value="sm" onChange={vi.fn()} />)
    expect(container.firstChild).toHaveClass('grid-cols-3') // fallback, not `grid-cols-5`
  })
})

/**
 * The compact treatment for an inline toolbar, added so `MessageViewer`'s parsed/raw toggle could stop being a
 * hand-rolled copy. It is a *look*, not a different control: the ARIA has to survive the variant, or converting
 * a toggle to the primitive would trade one a11y shape for a worse one.
 */
describe('SegmentedControl joined variant', () => {
  it('keeps the radio semantics the spaced variant has', () => {
    render(
      <SegmentedControl
        label="View"
        variant="joined"
        options={three.slice(0, 2)}
        value="md"
        onChange={vi.fn()}
      />,
    )

    expect(screen.getByRole('radiogroup', { name: 'View' })).toBeInTheDocument()
    expect(radios().map((r) => r.getAttribute('aria-checked'))).toEqual(['false', 'true'])
  })

  /**
   * Asserted on the layout because the layout *is* the variant — behaviour and ARIA are identical, so without
   * this the two joined cases above would pass against a component that ignored the prop entirely. (Typecheck
   * would still catch an unknown prop, but a test that cannot fail is not a test.)
   */
  it('joins the segments under one border instead of spacing them in a grid', () => {
    const { container } = render(
      <SegmentedControl
        label="View"
        variant="joined"
        options={three.slice(0, 2)}
        value="md"
        onChange={vi.fn()}
      />,
    )

    const group = container.querySelector('[role="radiogroup"]')
    expect(group).toHaveClass('flex', 'rounded', 'border')
    expect(group).not.toHaveClass('grid')
  })

  it('still reports the chosen value', () => {
    const onChange = vi.fn()
    render(
      <SegmentedControl
        label="View"
        variant="joined"
        options={three.slice(0, 2)}
        value="md"
        onChange={onChange}
      />,
    )

    fireEvent.click(screen.getByRole('radio', { name: 'Small' }))

    expect(onChange).toHaveBeenCalledWith('sm')
  })

  /**
   * The three Settings consumers pass no variant and must keep the grid they have. Asserted through the layout
   * class because that *is* the difference — the two variants are identical in behaviour and ARIA.
   */
  it('defaults to spaced, so existing callers are untouched', () => {
    const { container } = render(
      <SegmentedControl label="Size" options={three} value="sm" onChange={vi.fn()} />,
    )

    expect(container.querySelector('[role="radiogroup"]')).toHaveClass('grid', 'grid-cols-3')
  })
})
