import { act, renderHook } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { ReactNode } from 'react'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'

// The live connection's "connected" signal, captured so a test can say the connection came up. The rest of the
// module stays real, `trackSubscriptions` included.
const connectedListeners = new Set<() => void>()
vi.mock('../api/signalr.js', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/signalr.js')>()),
  onConnected: (listener: () => void) => {
    connectedListeners.add(listener)
    return () => connectedListeners.delete(listener)
  },
}))
const connect = () =>
  act(async () => {
    for (const listener of connectedListeners) listener()
  })
import type { FeedColumnDef } from '../shared/feedColumns.js'
import { useLiveFeed } from '../shared/useLiveFeed.js'

// The hook both stream views build their feed on. `StreamViews.test.tsx` drives it through each view, which is
// where the behaviour is pinned; what it cannot see is the hook's contract with its callers — that the
// subscription follows the workspace and nothing else, and that *every* prop handed to the pane keeps its
// identity across a batch for another source, not only the one prop a render counter happens to exercise.

interface Row {
  source: string
  text: string
  _key: string
  _t: number
  byteLength: number
}

const REGISTRY: FeedColumnDef<Row>[] = [
  { id: 'text', labelKey: 'columns.type', value: (r) => r.text },
]

const row = (source: string, text: string, t: number): Row => ({
  source,
  text,
  _key: `${source}-${t}`,
  _t: t,
  byteLength: 1,
})

/** A subscription double that hands its delivery callback back to the test and records every (un)subscribe. */
function eventSource() {
  let deliver: ((sourceId: string, rows: Row[]) => void) | null = null
  const unsubscribe = vi.fn()
  const subscribe = vi.fn((_ws: string, d: (sourceId: string, rows: Row[]) => void) => {
    deliver = d
    return Promise.resolve(unsubscribe)
  })
  const push = async (sourceId: string, ...rows: Row[]) => {
    if (!deliver) throw new Error('not subscribed')
    const d = deliver
    await act(async () => d(sourceId, rows))
  }
  return { subscribe, unsubscribe, push }
}

/**
 * A read-back double: what the instances hold, as the backend would answer it. `held` is what the next read
 * returns, so a test can say an instance produced something while no connection was up.
 */
function readBack() {
  const held: { sourceId: string; rows: Row[] }[] = []
  const read = vi.fn(async (_ws: string, deliver: (sourceId: string, rows: Row[]) => void) => {
    for (const { sourceId, rows } of held) deliver(sourceId, rows)
  })
  return { held, read }
}

interface Props {
  workspaceId: string
  selectedId: string | null
  subscribe: ReturnType<typeof eventSource>['subscribe']
  read?: ReturnType<typeof readBack>['read']
  sourceLabels: ReadonlyMap<string, string>
}

const NOTHING_HELD = readBack().read

const fetchMessage = vi.fn()

function renderFeed(initial: Props) {
  return renderHook(
    (p: Props) =>
      useLiveFeed<Row>({
        workspaceId: p.workspaceId,
        selectedId: p.selectedId,
        // Inline on purpose: the subscription must follow the workspace, not this function's identity.
        subscribe: (ws, deliver) => p.subscribe(ws, deliver),
        read: (ws, deliver) => (p.read ?? NOTHING_HELD)(ws, deliver),
        fetchMessage,
        registry: REGISTRY,
        columnsPath: 'test.feedColumns',
        bufferPath: 'test.feedBuffer',
        sourceKey: 'source',
        sourceLabels: p.sourceLabels,
        sourceColumnLabel: 'Source',
      }),
    {
      initialProps: initial,
      wrapper: ({ children }: { children: ReactNode }) => (
        <SettingsProvider>{children}</SettingsProvider>
      ),
    },
  )
}

beforeEach(() => {
  localStorage.clear()
  vi.clearAllMocks()
  connectedListeners.clear()
})

describe('useLiveFeed', () => {
  it('subscribes once per workspace, whatever else re-renders it', async () => {
    const events = eventSource()
    const props: Props = {
      workspaceId: 'w1',
      selectedId: 'a',
      subscribe: events.subscribe,
      sourceLabels: new Map(),
    }
    const { rerender, unmount } = renderFeed(props)
    await act(async () => {})

    rerender({ ...props, selectedId: 'b', sourceLabels: new Map([['a', 'Alpha']]) })
    await events.push('a', row('a', 'one', 1))
    expect(events.subscribe).toHaveBeenCalledTimes(1)
    expect(events.unsubscribe).not.toHaveBeenCalled()

    rerender({ ...props, workspaceId: 'w2' })
    await act(async () => {})
    expect(events.unsubscribe).toHaveBeenCalledTimes(1)
    expect(events.subscribe).toHaveBeenCalledTimes(2)
    expect(events.subscribe).toHaveBeenLastCalledWith('w2', expect.any(Function))

    unmount()
    expect(events.unsubscribe).toHaveBeenCalledTimes(2)
  })

  it('keeps every pane prop identical when an unrelated source receives a batch', async () => {
    const events = eventSource()
    const { result } = renderFeed({
      workspaceId: 'w1',
      selectedId: 'a',
      subscribe: events.subscribe,
      sourceLabels: new Map(),
    })
    await act(async () => {})
    await events.push('a', row('a', 'one', 1))
    const before = result.current.pane
    expect(before.rows.map((r) => r.text)).toEqual(['one'])

    await events.push('b', row('b', 'two', 2))

    const after = result.current.pane
    // Compared key by key, so a failure names the prop that lost its identity.
    for (const key of Object.keys(before) as (keyof typeof before)[]) {
      expect({ key, same: Object.is(after[key], before[key]) }).toEqual({ key, same: true })
    }
  })

  it('labels aggregated rows by their source, falling back to the id of one no longer listed', async () => {
    const events = eventSource()
    const { result } = renderFeed({
      workspaceId: 'w1',
      selectedId: 'a',
      subscribe: events.subscribe,
      sourceLabels: new Map([['a', 'Alpha']]),
    })
    await act(async () => {})
    await events.push('a', row('a', 'one', 1))
    await events.push('gone', row('gone', 'two', 2))

    act(() => result.current.pane.onAggregateChange(true))

    const { rows, columns, total } = result.current.pane
    expect(columns[0]).toEqual({ key: '_source', label: 'Source' })
    expect(rows.map((r) => [(r as Row & { _source: string })._source, r.text])).toEqual([
      ['Alpha', 'one'],
      ['gone', 'two'],
    ])
    expect(total).toBe(2)
  })

  it('reports a total only while the shown rows can differ from what is held', async () => {
    const events = eventSource()
    const { result } = renderFeed({
      workspaceId: 'w1',
      selectedId: 'a',
      subscribe: events.subscribe,
      sourceLabels: new Map(),
    })
    await act(async () => {})
    await events.push('a', row('a', 'one', 1), row('a', 'two', 2))
    expect(result.current.pane.total).toBeUndefined()

    act(() => result.current.pane.onFilterQueryChange('two'))

    expect(result.current.pane.rows.map((r) => r.text)).toEqual(['two'])
    expect(result.current.pane.filtered).toBe(true)
    expect(result.current.pane.total).toBe(2)
  })

  // The hub pushes each row once and does not replay it, so a row pushed before this view's connection came up —
  // or while it was down — reaches the feed only by reading it back. These pin the read-back's half of the hook.
  describe('reading back what was produced while the connection was not up', () => {
    it('shows what an instance produced before the live connection came up', async () => {
      const events = eventSource()
      const held = readBack()
      const { result } = renderFeed({
        workspaceId: 'w1',
        selectedId: 'a',
        subscribe: events.subscribe,
        read: held.read,
        sourceLabels: new Map(),
      })
      await act(async () => {})
      expect(result.current.pane.rows).toEqual([])

      // The instance produces two messages, and only then does the hub connect: neither was ever pushed here.
      held.held.push({ sourceId: 'a', rows: [row('a', 'one', 1), row('a', 'two', 2)] })
      await connect()

      expect(result.current.pane.rows.map((r) => r.text)).toEqual(['one', 'two'])
    })

    it('reads on mount too, for a view that opens after the connection is already up', async () => {
      const events = eventSource()
      const held = readBack()
      held.held.push({ sourceId: 'a', rows: [row('a', 'one', 1)] })

      const { result } = renderFeed({
        workspaceId: 'w1',
        selectedId: 'a',
        subscribe: events.subscribe,
        read: held.read,
        sourceLabels: new Map(),
      })
      await act(async () => {})

      expect(held.read).toHaveBeenCalledWith('w1', expect.any(Function))
      expect(result.current.pane.rows.map((r) => r.text)).toEqual(['one'])
    })

    it('shows a row that arrived both ways once, and in the order it happened', async () => {
      const events = eventSource()
      const held = readBack()
      const { result } = renderFeed({
        workspaceId: 'w1',
        selectedId: 'a',
        subscribe: events.subscribe,
        read: held.read,
        sourceLabels: new Map(),
      })
      await act(async () => {})
      // Pushed live first; the read-back then holds it too, beside an older row the push never carried.
      await events.push('a', row('a', 'two', 2))
      held.held.push({ sourceId: 'a', rows: [row('a', 'one', 1), row('a', 'two', 2)] })

      await connect()

      expect(result.current.pane.rows.map((r) => r.text)).toEqual(['one', 'two'])
    })

    it('leaves every pane prop identical when a re-read finds nothing new', async () => {
      const events = eventSource()
      const held = readBack()
      held.held.push({ sourceId: 'a', rows: [row('a', 'one', 1)] })
      const { result } = renderFeed({
        workspaceId: 'w1',
        selectedId: 'a',
        subscribe: events.subscribe,
        read: held.read,
        sourceLabels: new Map(),
      })
      await act(async () => {})
      const before = result.current.pane

      await connect()

      const after = result.current.pane
      for (const key of Object.keys(before) as (keyof typeof before)[]) {
        expect({ key, same: Object.is(after[key], before[key]) }).toEqual({ key, same: true })
      }
    })

    it('drops a read that answers after the workspace changed', async () => {
      const events = eventSource()
      let answer: (() => void) | null = null
      const read = vi.fn(
        (_ws: string, deliver: (sourceId: string, rows: Row[]) => void) =>
          new Promise<void>((resolve) => {
            answer = () => {
              deliver('old', [row('old', 'stale', 1)])
              resolve()
            }
          }),
      )
      const props: Props = {
        workspaceId: 'w1',
        selectedId: 'old',
        subscribe: events.subscribe,
        read,
        sourceLabels: new Map(),
      }
      const { result, rerender } = renderFeed(props)
      await act(async () => {})
      const w1Answer = answer!

      rerender({ ...props, workspaceId: 'w2' })
      await act(async () => w1Answer())

      expect(result.current.pane.rows).toEqual([])
    })

    it('stops re-reading once unmounted', async () => {
      const events = eventSource()
      const held = readBack()
      const { unmount } = renderFeed({
        workspaceId: 'w1',
        selectedId: 'a',
        subscribe: events.subscribe,
        read: held.read,
        sourceLabels: new Map(),
      })
      await act(async () => {})

      unmount()

      expect(connectedListeners.size).toBe(0)
    })
  })
})
