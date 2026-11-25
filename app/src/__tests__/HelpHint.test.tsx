import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect } from 'vitest'
import { HelpHint } from '../shared/ui/HelpHint.jsx'

const toggle = () => screen.getByRole('button', { name: 'About Segments' })

describe('HelpHint', () => {
  it('shows its title and keeps the explanation out of sight until asked', () => {
    render(<HelpHint title="Segments">How segments work.</HelpHint>)

    expect(screen.getByText('Segments')).toBeVisible()
    expect(screen.getByText('How segments work.')).not.toBeVisible()
    expect(toggle()).toHaveAttribute('aria-expanded', 'false')
  })

  it('shows and hides the explanation from its control', () => {
    render(<HelpHint title="Segments">How segments work.</HelpHint>)

    fireEvent.click(toggle())
    expect(screen.getByText('How segments work.')).toBeVisible()
    expect(toggle()).toHaveAttribute('aria-expanded', 'true')

    fireEvent.click(toggle())
    expect(screen.getByText('How segments work.')).not.toBeVisible()
  })

  it('names the explanation it controls, whether or not it is showing', () => {
    // Hidden rather than unmounted, so aria-controls never points at an element that is not there.
    render(<HelpHint title="Segments">How segments work.</HelpHint>)

    const controlled = document.getElementById(toggle().getAttribute('aria-controls') ?? '')
    expect(controlled).toHaveTextContent('How segments work.')
  })
})
