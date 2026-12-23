import { useCallback, useEffect, useEffectEvent, useState } from 'react'
import { onConnected, trackSubscriptions } from '../api/signalr.js'
import { reportError } from './reportError.js'

/** What a workspace's `subscribe` wires its SignalR events to. */
export interface LiveListTriggers {
  /** Re-fetch now — for lifecycle events, which are rare and each change what a row shows. */
  refresh: () => void
  /** Re-fetch at most once per window — for per-message activity, which can arrive many times a second. */
  scheduleRefresh: () => void
}

interface LiveInstanceListOptions<T> {
  /**
   * Fetches the workspace's instances. **Must be stable** — pass the `Api` method itself, never an inline arrow:
   * it keys the fetch, so a new function each render refetches each render, and every answer re-renders.
   */
  list: (workspaceId: string) => Promise<T[]>
  idOf: (item: T) => string
  /**
   * The events that should move the list, as `on*` subscriptions. Read when the workspace changes rather than
   * on every render, so an inline function here is fine.
   */
  subscribe: (workspaceId: string, triggers: LiveListTriggers) => Promise<() => void>[]
}

/**
 * How long per-message activity is coalesced. Long enough that a busy feed costs a couple of list calls a
 * second rather than one per batch; short enough that a counter still reads as live.
 */
const ACTIVITY_WINDOW_MS = 500

/**
 * A workspace's instance list — streams or receivers — kept live by its SignalR events, and the one instance
 * whose feed is shown.
 *
 * Shared because none of it is direction-specific, which is the parity rule's test: both workspaces need the
 * list fetched on mount, re-fetched as their instances run, and a selection that always resolves to a real row.
 * What *is* per direction — which events move the list, and why — stays at the call site, in `subscribe`.
 *
 * A failed fetch is swallowed and leaves the list as it was: the list is a view of state the controls act on,
 * and a failure of the control itself is `useWorkspaceControl`'s to report.
 */
export function useLiveInstanceList<T>(
  workspaceId: string,
  { list, idOf, subscribe }: LiveInstanceListOptions<T>,
) {
  const [items, setItems] = useState<T[]>([])
  const [selectedId, setSelectedId] = useState<string | null>(null)

  // A useCallback, not an effect event like `subscribeTo` below: it is returned to the workspace, and
  // `useWorkspaceControl` calls it from event handlers (`.then(refresh)`), where an effect event may not be
  // called, and lists it as a dependency.
  const refresh = useCallback(
    () =>
      list(workspaceId)
        .then(setItems)
        // Kept as it was rather than emptied: a list that failed to refresh is stale, not empty. A backend that
        // has gone is the status banner's to say, so this only reports.
        .catch((err: unknown) => reportError('refreshing the instance list failed', err)),
    [list, workspaceId],
  )
  // `refresh` swallows its own failure, so `void` marks the dropped promise as deliberate.
  useEffect(() => {
    void refresh()
  }, [refresh])

  // The hub does not replay what it pushed while the connection was not up — before the first connect as much as
  // during a drop — so a row whose status or count changed then would stay wrong until something else moved it.
  // Every transition to connected is a reason to re-read.
  useEffect(() => onConnected(() => void refresh()), [refresh])

  // An effect event, so the subscription follows the workspace and not the identity of the caller's function.
  const subscribeTo = useEffectEvent((triggers: LiveListTriggers) =>
    subscribe(workspaceId, triggers),
  )
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout> | null = null
    const off = trackSubscriptions(
      subscribeTo({
        refresh: () => void refresh(),
        scheduleRefresh: () => {
          if (timer) return
          timer = setTimeout(() => {
            timer = null
            void refresh()
          }, ACTIVITY_WINDOW_MS)
        },
      }),
    )
    return () => {
      if (timer) clearTimeout(timer)
      off()
    }
  }, [workspaceId, refresh])

  // Derived so it always resolves to a real instance: the user's pick if it still exists, otherwise the first
  // (or none when the list is empty).
  const activeId =
    selectedId && items.some((item) => idOf(item) === selectedId)
      ? selectedId
      : items[0]
        ? idOf(items[0])
        : null

  return { items, refresh, activeId, select: setSelectedId }
}
