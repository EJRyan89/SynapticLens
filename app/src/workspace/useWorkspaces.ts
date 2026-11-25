import { useCallback, useEffect, useRef, useState } from 'react'
import { Api } from '../api/http.js'
import { useSettings } from '../settings/settingsContext.js'
import type { WorkspaceTab } from './workspaceContext.js'
import { TYPE_STYLE } from './workspaceTypes.js'
import { reportError } from '../shared/reportError.js'
import { raiseNotice, reasonOf } from '../shared/appNotices.js'

const SESSION_KEY = 'synapticlens.session'

type SavedSession = {
  tabs?: { type: string; displayName: string }[]
  activeIndex?: number
  counters?: Record<string, number>
}

const bridge = () => (typeof window !== 'undefined' ? window.synapticLens : undefined)

/**
 * What the last session saved, or null for none. A session that exists but cannot be read is also null — the
 * window opens with no tabs — but it is said first: the user turned restoring on, so an empty strip with no
 * explanation reads as the app having forgotten. (Electron's main process keeps the unreadable file aside; this
 * is the renderer saying so, and the only report on the browser road.)
 */
async function loadSession(): Promise<SavedSession | null> {
  const failed = (err: unknown): null => {
    reportError('reading the tab session failed', err)
    raiseNotice('sessionNotRead', reasonOf(err))
    return null
  }
  const b = bridge()
  if (b?.getSession) {
    try {
      return (await b.getSession()) as SavedSession
    } catch (err: unknown) {
      return failed(err)
    }
  }
  try {
    const raw = localStorage.getItem(SESSION_KEY)
    return raw ? (JSON.parse(raw) as SavedSession) : null
  } catch (err: unknown) {
    return failed(err)
  }
}
function saveSession(layout: unknown): void {
  const b = bridge()
  if (b?.saveSession) {
    // Fire-and-forget by design — the caller is a render-time effect and must not wait on disk. But a failure
    // means the tab layout silently will not come back next launch, so it is reported rather than dropped. The
    // localStorage fallback below already swallows its own failure for the same reason.
    b.saveSession(layout).catch((err: unknown) => reportError('saving the tab session failed', err))
    return
  }
  try {
    localStorage.setItem(SESSION_KEY, JSON.stringify(layout))
  } catch (err: unknown) {
    // The browser path: storage full, or blocked. The layout will not come back, and there is no disk to blame.
    reportError('saving the tab session to browser storage failed', err)
  }
}
/**
 * Raises each per-type count to at least the saved one, so numbering carries on across launches. A maximum rather
 * than a copy, because the user may have opened a tab while the saved session was still being read.
 */
function mergeCounters(into: Record<string, number>, saved: unknown): void {
  if (typeof saved !== 'object' || saved === null) return
  for (const [type, count] of Object.entries(saved)) {
    if (Number.isInteger(count)) into[type] = Math.max(into[type] ?? 0, count as number)
  }
}

/** Closes workspaces a restore re-created but cannot show, so none is left on the backend with no tab to stop it. */
async function closeStrays(strays: WorkspaceTab[]): Promise<void> {
  await Promise.all(
    strays.map((ws) =>
      Api.closeWorkspace(ws.workspaceId).catch((err: unknown) =>
        reportError('closing a workspace the restore could not show failed', err),
      ),
    ),
  )
}

function clearSession(): void {
  const b = bridge()
  if (b?.clearSession) {
    b.clearSession().catch((err: unknown) => reportError('clearing the tab session failed', err))
    return
  }
  try {
    localStorage.removeItem(SESSION_KEY)
  } catch (err: unknown) {
    reportError('clearing the tab session from browser storage failed', err)
  }
}

/**
 * Manages the set of open workspace tabs: open (any number, any type), rename, close, select.
 * When the `restoreTabsOnLaunch` setting is on, the tab layout (type, name, order, active) is persisted
 * and re-created on launch — backend stream/receiver/import state is not restored (it is in-memory by design).
 */
export function useWorkspaces() {
  const { restoreTabsOnLaunch } = useSettings()
  const [tabs, setTabs] = useState<WorkspaceTab[]>([])
  const [activeId, setActiveId] = useState<string | null>(null)
  const [hydrated, setHydrated] = useState(false)
  // Per-type counts, so names number within their use case (Simulator 1, Receiver 1, Simulator 2, …) rather than
  // across all tabs. Held by the hook rather than the module, so a count belongs to one strip and a fresh mount
  // starts at 1; saved in the session blob, so numbering carries on across launches. A ref because `open` needs the
  // next number at once, and a state updater cannot hand its result back to the caller that needs the name.
  const counters = useRef<Record<string, number>>({})
  const didHydrate = useRef(false)
  // Whether the hook is mounted *now*. Not a `cancelled` flag in the restore's own closure: StrictMode unmounts and
  // remounts on the first render and the guard above stops the remount restoring again, so the first mount's
  // restore is the only one there is — and a flag its cleanup had set would discard every restored tab.
  const mounted = useRef(false)
  const wasPersisting = useRef(restoreTabsOnLaunch)
  const pastHydration = useRef(false)

  useEffect(() => {
    mounted.current = true
    return () => {
      mounted.current = false
    }
  }, [])

  // Rehydrate the saved layout once on mount, re-creating backend workspaces (which get fresh ids).
  // Ref-guarded so React StrictMode's double-invoked effect can't create duplicate tabs.
  useEffect(() => {
    if (didHydrate.current) return
    didHydrate.current = true
    ;(async () => {
      if (restoreTabsOnLaunch) {
        const saved = await loadSession()
        mergeCounters(counters.current, saved?.counters)
        // Drop tabs of a type this build no longer ships (e.g. an Analyzer tab saved by an older
        // version) so a stale session can't restore a dead tab.
        const savedTabs = (Array.isArray(saved?.tabs) ? saved.tabs : []).filter((t) =>
          Object.hasOwn(TYPE_STYLE, t.type),
        )
        if (savedTabs.length) {
          // All at once, and all or nothing: a strip missing some of its tabs is not the layout that was saved,
          // and the saved one stays in storage for the next launch to try again.
          const settled = await Promise.allSettled(
            savedTabs.map((t) => Api.createWorkspace(t.type, t.displayName)),
          )
          const created = settled.flatMap((r) => (r.status === 'fulfilled' ? [r.value] : []))
          const failure = settled.find((r) => r.status === 'rejected')
          if (failure) {
            // The strip stays empty, and the user is told why — otherwise their saved layout simply vanished.
            reportError('re-creating the saved tabs failed', failure.reason)
            raiseNotice('sessionNotRestored', reasonOf(failure.reason))
          }
          if (failure || !mounted.current) {
            await closeStrays(created)
          } else {
            setTabs(created)
            const idx = Number.isInteger(saved?.activeIndex)
              ? (saved?.activeIndex as number)
              : created.length - 1
            setActiveId(
              created[idx]?.workspaceId ?? created[created.length - 1]?.workspaceId ?? null,
            )
          }
        }
      }
      if (mounted.current) setHydrated(true)
    })().catch((err: unknown) => {
      // `loadSession` and the restore each handle their own failures, so nothing above is expected to throw. This is
      // the backstop that keeps an unforeseen one from leaving the strip un-hydrated, and so never saving, for good.
      reportError('restoring the tab session failed', err)
      if (mounted.current) setHydrated(true)
    })
  }, [restoreTabsOnLaunch])

  // Persist layout on change while enabled; clear the saved layout when the toggle flips off.
  //
  // The run that hydration itself triggers is not a change and saves nothing. It shows either what storage already
  // holds, or an empty strip because the session could not be read or re-created — and saving that would erase the
  // layout the user was just told about, one render after telling them. So storage is left as it was until a tab is
  // opened, closed, renamed or selected, or the toggle moves; every later run of this effect is one of those. That
  // run is never a StrictMode replay, which only repeats the mount, where `hydrated` is still false.
  useEffect(() => {
    if (!hydrated) return
    const wasOn = wasPersisting.current
    wasPersisting.current = restoreTabsOnLaunch
    const hydrationRun = !pastHydration.current
    pastHydration.current = true
    if (hydrationRun && wasOn === restoreTabsOnLaunch) return
    if (restoreTabsOnLaunch) {
      saveSession({
        version: 1,
        tabs: tabs.map((t) => ({ type: t.type, displayName: t.displayName })),
        activeIndex: tabs.findIndex((t) => t.workspaceId === activeId),
        counters: { ...counters.current },
      })
    } else if (wasOn) {
      clearSession() // just turned off — honor "off = no save" by removing any stored layout
    }
  }, [tabs, activeId, restoreTabsOnLaunch, hydrated])

  // `initialSourceId` opens the tab already pointed at a source — what a Landing recent-item action does. It
  // rides on the tab rather than going through `createWorkspace`, because the backend has no such concept and
  // the persistence effect above only writes `{type, displayName}`, so it cannot leak into a restored session.
  const open = useCallback(async (type: string, initialSourceId?: string) => {
    const number = (counters.current[type] ?? 0) + 1
    counters.current[type] = number
    const displayName = `${type} ${number}`
    const ws = await Api.createWorkspace(type, displayName)
    const tab: WorkspaceTab = initialSourceId ? { ...ws, initialSourceId } : ws
    setTabs((prev) => [...prev, tab])
    setActiveId(tab.workspaceId)
    return tab
  }, [])

  const rename = useCallback(async (id: string, displayName: string) => {
    await Api.renameWorkspace(id, displayName)
    setTabs((prev) => prev.map((t) => (t.workspaceId === id ? { ...t, displayName } : t)))
  }, [])

  const close = useCallback(async (id: string) => {
    await Api.closeWorkspace(id)
    setTabs((prev) => {
      // Where it sat, so the tab that takes over is its right-hand neighbour — what browsers and editors do.
      // After the filter, `remaining[closedAt]` *is* that neighbour, because everything to the right shifted
      // down one. Closing the rightmost puts `closedAt` past the end, and the fallback lands on the new last,
      // which is the tab on the left.
      const closedAt = prev.findIndex((t) => t.workspaceId === id)
      const remaining = prev.filter((t) => t.workspaceId !== id)
      const successor = remaining[closedAt] ?? remaining[remaining.length - 1]
      setActiveId((cur) => (cur === id ? (successor?.workspaceId ?? null) : cur))
      return remaining
    })
  }, [])

  return { tabs, activeId, setActiveId, open, rename, close }
}
