import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'
import { Alert } from '../shared/ui/Alert.js'

// The one shape every failure with no panel of its own takes: the status banner, the app's notices, and an error
// boundary's fallback. What is pinned is what a screen reader is told and that the controls are reachable; the
// colour is the tokens', held by themeContrast.test.ts.

describe('Alert', () => {
  it('is announced at once as an alert by default, with its title and its explanation', () => {
    render(<Alert title="The service stopped">It exited with code 3.</Alert>)

    const alert = screen.getByRole('alert')
    expect(alert).toHaveTextContent('The service stopped')
    expect(alert).toHaveTextContent('It exited with code 3.')
  })

  it('can be a polite status instead, for a state that is expected to pass', () => {
    render(
      <Alert tone="warning" live="status" title="Reconnecting">
        Live updates paused.
      </Alert>,
    )

    expect(screen.getByRole('status')).toHaveTextContent('Reconnecting')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('renders the actions it is given', () => {
    const restart = vi.fn()
    render(
      <Alert title="Gone" actions={<button onClick={restart}>Restart</button>}>
        Gone for good.
      </Alert>,
    )

    fireEvent.click(screen.getByRole('button', { name: 'Restart' }))
    expect(restart).toHaveBeenCalled()
  })

  it('offers a named dismiss only when it can be dismissed', () => {
    const dismiss = vi.fn()
    const { rerender } = render(<Alert title="Saved nothing">Settings were not saved.</Alert>)
    expect(screen.queryByRole('button')).not.toBeInTheDocument()

    rerender(
      <Alert title="Saved nothing" onDismiss={dismiss} dismissLabel="Dismiss">
        Settings were not saved.
      </Alert>,
    )
    fireEvent.click(screen.getByRole('button', { name: 'Dismiss' }))
    expect(dismiss).toHaveBeenCalled()
  })
})
