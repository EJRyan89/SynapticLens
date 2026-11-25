import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'

import { Checkbox } from '../shared/ui/index.js'

describe('Checkbox', () => {
  it('keeps the native checkbox inside the chip, hidden but reachable by its label', () => {
    const onChange = vi.fn()
    render(<Checkbox variant="chip" label="pcd-dec" checked={false} onChange={onChange} />)
    const box = screen.getByRole('checkbox', { name: 'pcd-dec' })

    expect(box).toHaveClass('sr-only')
    fireEvent.click(box)
    expect(onChange).toHaveBeenCalledOnce()
  })

  it('puts the tooltip on the label, the element a hidden input leaves the pointer on', () => {
    render(<Checkbox variant="chip" label="pcd-dec" title="IHE PCD DEC" />)

    expect(screen.getByRole('checkbox').closest('label')).toHaveAttribute('title', 'IHE PCD DEC')
    expect(screen.getByRole('checkbox')).not.toHaveAttribute('title')
  })

  /**
   * The checked chip's surface is a token so the contrast gate measures it, and an opaque one, so it reads the
   * same on the pickers' `--bg` as on the settings dialog's `--surface`. As `bg-accent/15` it was neither.
   */
  it('paints the checked chip from a token rather than an alpha blend', () => {
    render(<Checkbox variant="chip" label="pcd-dec" checked readOnly />)
    const chip = screen.getByRole('checkbox').closest('label')!

    expect(chip.className).toContain('has-[:checked]:bg-surface-selected')
    expect(chip.className).toContain('has-[:checked]:border-accent')
    expect(chip.className).not.toMatch(/bg-accent\//)
  })

  it('gives the row variant none of the chip styling', () => {
    render(<Checkbox label="Validate on receive" />)
    const box = screen.getByRole('checkbox', { name: 'Validate on receive' })

    expect(box).not.toHaveClass('sr-only')
    expect(box.closest('label')!.className).not.toContain('has-[:checked]')
  })
})
