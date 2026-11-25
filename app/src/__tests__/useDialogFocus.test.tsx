import { useState } from 'react'
import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect } from 'vitest'
import { useDialogFocus } from '../shared/useDialogFocus.js'

/** A page with an opener, a modal holding three controls, and something behind it that must not get focus. */
function Harness() {
  const [open, setOpen] = useState(false)
  const ref = useDialogFocus<HTMLDivElement>(open)
  return (
    <>
      <button onClick={() => setOpen(true)}>Open</button>
      <button>Behind</button>
      {open && (
        <div ref={ref} role="dialog" aria-modal="true" aria-label="Modal" tabIndex={-1}>
          <button>First</button>
          <button tabIndex={-1}>Roving, not a stop</button>
          <input aria-label="Middle" />
          <button onClick={() => setOpen(false)}>Last</button>
        </div>
      )}
    </>
  )
}

const press = (key: string, shiftKey = false) =>
  fireEvent.keyDown(document.activeElement ?? document.body, { key, shiftKey })

describe('useDialogFocus (modal focus: in, held, back)', () => {
  it('moves focus into the dialog when it opens', () => {
    render(<Harness />)
    screen.getByText('Open').focus()
    fireEvent.click(screen.getByText('Open'))

    expect(document.activeElement).toBe(screen.getByRole('dialog'))
  })

  it('wraps Tab from the last control to the first', () => {
    render(<Harness />)
    fireEvent.click(screen.getByText('Open'))
    screen.getByText('Last').focus()

    press('Tab')

    expect(document.activeElement).toBe(screen.getByText('First'))
  })

  it('wraps Shift+Tab from the first control to the last', () => {
    render(<Harness />)
    fireEvent.click(screen.getByText('Open'))
    screen.getByText('First').focus()

    press('Tab', true)

    expect(document.activeElement).toBe(screen.getByText('Last'))
  })

  it('keeps Shift+Tab inside when focus is on the dialog itself, where it starts', () => {
    render(<Harness />)
    fireEvent.click(screen.getByText('Open'))

    press('Tab', true)

    expect(document.activeElement).toBe(screen.getByText('Last'))
  })

  it('returns focus to whatever opened the dialog when it closes', () => {
    render(<Harness />)
    const opener = screen.getByText('Open')
    opener.focus()
    fireEvent.click(opener)
    fireEvent.click(screen.getByText('Last'))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(opener)
  })
})
