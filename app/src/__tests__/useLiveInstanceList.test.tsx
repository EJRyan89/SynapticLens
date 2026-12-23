import { act, renderHook } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useLiveInstanceList, type LiveListTriggers } from '../shared/useLiveInstanceList.js'

// The live connection's "connected" signal, captured so a test can say the connection came up or came back.
const connectedListeners = new Set<() => void>()
vi.mock('../api/signalr.js', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/signalr.js')>()),
  onConnected: (listener: () => void) => {
    connectedListeners.add(listener)
    return () => connectedListeners.delete(listener)
  },
}))

// The hook the Simulator and Receiver workspaces share for their instance lists. Both workspace suites drive it
// through the UI — an event arrives, the row changes — which is where the integration is pinned. What they
// cannot see is the timing: that a burst of activity costs one fetch, that nothing fires after unmount, and that
// a re-render does not resubscribe. Those are pinned here, against fake timers.

interface Item {
  id: string
}

const items = (...ids: string[]): Item[] => ids.map((id) => ({ id }))
const idOf = (item: Item) => item.id

/**
 * A subscription double that hands its triggers back to the test, and records every subscribe and unsubscribe,
 * so a test can fire "an event" without a SignalR connection and can see whether cleanup actually ran.
 */
function eventSource() {
  let triggers: LiveListTriggers | null = null
  const unsubscribe = vi.fn()
  const subscribe = vi.fn((_ws: string, t: LiveListTriggers) => {
    triggers = t
    return [Promise.resolve(unsubscribe)]
  })
  const fire = () => {
    if (!triggers) throw new Error('not subscribed')
    return triggers
  }
  return { subscribe, unsubscribe, fire }
}

// Lets the resolved list promise land and React commit the state it sets.
const settle = () => act(async () => {})

beforeEach(() => {
  vi.useFakeTimers()
})

afterEach(() => {
  vi.useRealTimers()
})

describe('useLiveInstanceList', () => {
  it('lists on mount, and again for a different workspace', async () => {
    const list = vi.fn(() => Promise.resolve(items('a')))
    const { subscribe } = eventSource()
    const { rerender } = renderHook(
      ({ ws }) => useLiveInstanceList(ws, { list, idOf, subscribe }),
      { initialProps: { ws: 'ws-1' } },
    )
    await settle()
    expect(list).toHaveBeenCalledTimes(1)
    expect(list).toHaveBeenLastCalledWith('ws-1')

    rerender({ ws: 'ws-2' })
    await settle()
    expect(list).toHaveBeenCalledTimes(2)
    expect(list).toHaveBeenLastCalledWith('ws-2')
  })

  it('coalesces a burst of activity into one fetch, and fetches again after the window', async () => {
    const list = vi.fn(() => Promise.resolve(items('a')))
    const { subscribe, fire } = eventSource()
    renderHook(() => useLiveInstanceList('ws', { list, idOf, subscribe }))
    await settle()
    list.mockClear()

    fire().scheduleRefresh()
    fire().scheduleRefresh()
    fire().scheduleRefresh()
    await act(async () => {
      await vi.advanceTimersByTimeAsync(499)
    })
    expect(list).not.toHaveBeenCalled()
    await act(async () => {
      await vi.advanceTimersByTimeAsync(1)
    })
    expect(list).toHaveBeenCalledTimes(1)

    fire().scheduleRefresh()
    await act(async () => {
      await vi.advanceTimersByTimeAsync(500)
    })
    expect(list).toHaveBeenCalledTimes(2)
  })

  it('fetches immediately on a lifecycle trigger, without waiting for the window', async () => {
    const list = vi.fn(() => Promise.resolve(items('a')))
    const { subscribe, fire } = eventSource()
    renderHook(() => useLiveInstanceList('ws', { list, idOf, subscribe }))
    await settle()
    list.mockClear()

    fire().refresh()
    expect(list).toHaveBeenCalledTimes(1)
  })

  it('unsubscribes on unmount, and a pending debounced fetch never fires', async () => {
    const list = vi.fn(() => Promise.resolve(items('a')))
    const { subscribe, unsubscribe, fire } = eventSource()
    const { unmount } = renderHook(() => useLiveInstanceList('ws', { list, idOf, subscribe }))
    await settle()
    list.mockClear()

    fire().scheduleRefresh()
    unmount()
    await act(async () => {
      await vi.advanceTimersByTimeAsync(1000)
    })
    expect(unsubscribe).toHaveBeenCalledTimes(1)
    expect(list).not.toHaveBeenCalled()
  })

  it('does not resubscribe when re-rendered with a new inline subscribe function', async () => {
    const list = vi.fn(() => Promise.resolve(items('a')))
    const first = eventSource()
    const { rerender } = renderHook(
      ({ subscribe }) => useLiveInstanceList('ws', { list, idOf, subscribe }),
      { initialProps: { subscribe: first.subscribe } },
    )
    await settle()

    const second = eventSource()
    rerender({ subscribe: second.subscribe })
    await settle()
    expect(first.subscribe).toHaveBeenCalledTimes(1)
    expect(first.unsubscribe).not.toHaveBeenCalled()
    expect(second.subscribe).not.toHaveBeenCalled()
  })

  it('keeps the items it has when a fetch fails', async () => {
    const list = vi.fn(() => Promise.resolve(items('a', 'b')))
    const { subscribe, fire } = eventSource()
    const { result } = renderHook(() => useLiveInstanceList('ws', { list, idOf, subscribe }))
    await settle()
    expect(result.current.items).toEqual(items('a', 'b'))

    list.mockImplementationOnce(() => Promise.reject(new Error('unreachable')))
    fire().refresh()
    await settle()
    expect(result.current.items).toEqual(items('a', 'b'))
  })

  it('re-reads the list whenever the live connection comes up, and stops listening on unmount', async () => {
    // Every event pushed while the connection was not up is gone — before the first connect as much as during a
    // drop — so a status change or a message count that moved then would otherwise sit wrong on the row until
    // something else moved it.
    const list = vi.fn(() => Promise.resolve(items('a')))
    const { subscribe } = eventSource()
    const { unmount } = renderHook(() => useLiveInstanceList('ws', { list, idOf, subscribe }))
    await settle()
    list.mockClear()

    for (const listener of connectedListeners) listener()
    expect(list).toHaveBeenCalledTimes(1)

    unmount()
    expect(connectedListeners.size).toBe(0)
  })

  describe('the active item', () => {
    it('is null while the list is empty', async () => {
      const list = vi.fn(() => Promise.resolve(items()))
      const { subscribe } = eventSource()
      const { result } = renderHook(() => useLiveInstanceList('ws', { list, idOf, subscribe }))
      await settle()
      expect(result.current.activeId).toBeNull()
    })

    it('falls back to the first item when nothing is picked', async () => {
      const list = vi.fn(() => Promise.resolve(items('a', 'b')))
      const { subscribe } = eventSource()
      const { result } = renderHook(() => useLiveInstanceList('ws', { list, idOf, subscribe }))
      await settle()
      expect(result.current.activeId).toBe('a')
    })

    it('keeps a pick while it exists, and falls back once it is gone', async () => {
      const list = vi.fn(() => Promise.resolve(items('a', 'b')))
      const { subscribe, fire } = eventSource()
      const { result } = renderHook(() => useLiveInstanceList('ws', { list, idOf, subscribe }))
      await settle()

      act(() => result.current.select('b'))
      expect(result.current.activeId).toBe('b')

      list.mockImplementation(() => Promise.resolve(items('a', 'c')))
      fire().refresh()
      await settle()
      expect(result.current.activeId).toBe('a')
    })
  })
})
