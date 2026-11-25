import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'
import StartStopAllBar from '../shared/StartStopAllBar.jsx'

function setup(count: number) {
  const onStartAll = vi.fn()
  const onStopAll = vi.fn()
  const utils = render(
    <StartStopAllBar count={count} onStartAll={onStartAll} onStopAll={onStopAll} />,
  )
  return { ...utils, onStartAll, onStopAll }
}

describe('StartStopAllBar', () => {
  it('renders nothing when there are no items', () => {
    const { container } = setup(0)
    expect(container).toBeEmptyDOMElement()
  })

  it('shows both buttons whenever there is at least one item', () => {
    setup(1)
    expect(screen.getByRole('button', { name: 'Start All' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Stop All' })).toBeInTheDocument()
  })

  it('fires the matching callback for each button', () => {
    const { onStartAll, onStopAll } = setup(3)

    fireEvent.click(screen.getByRole('button', { name: 'Start All' }))
    expect(onStartAll).toHaveBeenCalledTimes(1)
    expect(onStopAll).not.toHaveBeenCalled()

    fireEvent.click(screen.getByRole('button', { name: 'Stop All' }))
    expect(onStopAll).toHaveBeenCalledTimes(1)
  })
})
