import { act, render, screen, fireEvent } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import '../i18n/index.js'
import type { ApiState } from '../workspace/apiState.js'

// The live connection's state, driven by hand: the real module would need a hub to be in any state but idle.
let live = 'connected'
const liveListeners = new Set<() => void>()
const reconnect = vi.fn(() => Promise.resolve())
vi.mock('../api/signalr.js', () => ({
  getLiveState: () => live,
  subscribeLiveState: (listener: () => void) => {
    liveListeners.add(listener)
    return () => liveListeners.delete(listener)
  },
  reconnect: () => reconnect(),
}))

import StatusBanner from '../workspace/StatusBanner.js'

function setLive(next: string) {
  act(() => {
    live = next
    for (const listener of liveListeners) listener()
  })
}

/** A bridge whose API state the test sets, and whose pushes it can fire. */
function installBridge(initial: ApiState) {
  let push: ((state: ApiState) => void) | null = null
  const bridge = {
    getApiState: vi.fn(() => Promise.resolve(initial)),
    onApiState: vi.fn((cb: (state: ApiState) => void) => {
      push = cb
      return () => {
        push = null
      }
    }),
    relaunch: vi.fn(() => Promise.resolve()),
  }
  Object.assign(window, { synapticLens: bridge })
  return {
    bridge,
    push: (state: ApiState) =>
      act(() => {
        push?.(state)
      }),
  }
}

const settle = () => act(async () => {})

beforeEach(() => {
  live = 'connected'
  reconnect.mockClear()
})
afterEach(() => {
  delete (window as { synapticLens?: unknown }).synapticLens
})

describe('StatusBanner', () => {
  it('shows nothing while the backend runs and live updates are connected', async () => {
    installBridge({ status: 'running', port: 5000 })
    const { container } = render(<StatusBanner />)
    await settle()

    expect(container).toBeEmptyDOMElement()
  })

  it('says the service could not start, why, and offers a restart that relaunches the app', async () => {
    const { bridge } = installBridge({
      status: 'failed',
      cause: 'spawn',
      detail: 'spawn SynapticLens.Api ENOENT',
    })
    render(<StatusBanner />)
    await settle()

    const alert = screen.getByRole('alert')
    expect(alert).toHaveTextContent('The SynapticLens service could not start')
    expect(alert).toHaveTextContent('spawn SynapticLens.Api ENOENT')

    fireEvent.click(screen.getByRole('button', { name: 'Restart SynapticLens' }))
    expect(bridge.relaunch).toHaveBeenCalled()
  })

  it.each<[ApiState, string]>([
    [{ status: 'failed', cause: 'timeout' }, 'did not report that it was ready in time'],
    [{ status: 'failed', cause: 'exit', code: 3, signal: null }, 'exited with code 3'],
    [{ status: 'exited', code: null, signal: 'SIGKILL' }, 'ended by signal SIGKILL'],
    [{ status: 'exited', code: 1, signal: null }, 'exited with code 1'],
  ])('names the reason for %j', async (state, reason) => {
    installBridge(state)
    render(<StatusBanner />)
    await settle()

    expect(screen.getByRole('alert')).toHaveTextContent(reason)
  })

  it('follows the backend as it changes, without a reload', async () => {
    const { push } = installBridge({ status: 'running', port: 5000 })
    render(<StatusBanner />)
    await settle()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()

    push({ status: 'exited', code: 3, signal: null })

    expect(screen.getByRole('alert')).toHaveTextContent('The SynapticLens service stopped')
  })

  it('says live updates are reconnecting, politely, with nothing to press', async () => {
    installBridge({ status: 'running', port: 5000 })
    render(<StatusBanner />)
    await settle()

    setLive('reconnecting')

    expect(screen.getByRole('status')).toHaveTextContent('Reconnecting to live updates')
    expect(screen.queryByRole('button')).not.toBeInTheDocument()
  })

  it('says live updates stopped, and Reconnect tries again', async () => {
    installBridge({ status: 'running', port: 5000 })
    render(<StatusBanner />)
    await settle()

    setLive('disconnected')
    expect(screen.getByRole('alert')).toHaveTextContent('Live updates stopped')
    fireEvent.click(screen.getByRole('button', { name: 'Reconnect' }))

    expect(reconnect).toHaveBeenCalled()
  })

  it('shows only the backend when both are down, because a restart is the one thing that helps', async () => {
    // A dead backend also drops the live connection. Two banners would offer Reconnect against a process that is
    // not there to answer it.
    installBridge({ status: 'exited', code: 3, signal: null })
    render(<StatusBanner />)
    await settle()
    setLive('disconnected')

    expect(screen.getAllByRole('alert')).toHaveLength(1)
    expect(screen.queryByRole('button', { name: 'Reconnect' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Restart SynapticLens' })).toBeInTheDocument()
  })

  it('still reports live updates in a browser, where there is no bridge and no backend state', async () => {
    render(<StatusBanner />)
    await settle()
    setLive('disconnected')

    expect(screen.getByRole('alert')).toHaveTextContent('Live updates stopped')
  })
})
