import type { ReactNode } from 'react'
import { renderHook, act, waitFor } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'

// Mock the API so opening/restoring a workspace doesn't hit the network. Every created workspace gets an id no
// other call in the file shares, so a test names a tab by the id it was handed, never by a guess at its label.
vi.mock('../api/http.js', () => {
  let created = 0
  return {
    Api: {
      createWorkspace: vi.fn((type: string, displayName: string) =>
        Promise.resolve({ workspaceId: `ws-${++created}`, type, displayName }),
      ),
      renameWorkspace: vi.fn(() => Promise.resolve()),
      closeWorkspace: vi.fn(() => Promise.resolve()),
    },
  }
})

import { Api } from '../api/http.js'
import type { WorkspaceTab } from '../workspace/workspaceContext.js'
import { useWorkspaces } from '../workspace/useWorkspaces.js'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'
import { useSettings } from '../settings/settingsContext.js'
import { dismissNotice, getNotices } from '../shared/appNotices.js'

const wrapper = ({ children }: { children: ReactNode }) => (
  <SettingsProvider>{children}</SettingsProvider>
)

const enablePersistence = () =>
  localStorage.setItem(
    'synapticlens.settings',
    JSON.stringify({ version: 1, common: { theme: 'system', restoreTabsOnLaunch: true } }),
  )

beforeEach(() => {
  localStorage.clear()
  // `mockReset` rather than `clearAllMocks`: it also drops a `*Once` queue a failed test left behind, and puts back
  // the factory's implementation over any a test installed.
  vi.mocked(Api.createWorkspace).mockReset()
  vi.mocked(Api.renameWorkspace).mockReset()
  vi.mocked(Api.closeWorkspace).mockReset()
})

afterEach(() => {
  act(() => {
    for (const notice of getNotices()) dismissNotice(notice.id)
  })
  vi.restoreAllMocks() // the `console.error` spies; the `Api` mocks are `vi.fn`s, which this leaves alone
})

describe('useWorkspaces tab numbering', () => {
  it('numbers per use case, not across all tabs', async () => {
    const { result } = renderHook(() => useWorkspaces(), { wrapper })

    const opened: WorkspaceTab[] = []
    for (const type of ['Simulator', 'Receiver', 'Simulator']) {
      await act(async () => {
        opened.push(await result.current.open(type))
      })
    }

    expect(result.current.tabs.map((t) => t.workspaceId)).toEqual(opened.map((t) => t.workspaceId))
    expect(opened.map((t) => t.displayName)).toEqual(['Simulator 1', 'Receiver 1', 'Simulator 2'])
  })

  /**
   * The numbering belongs to the window's tab strip, not to the module. Two strips each start at 1 — which is what
   * lets the test above name its labels at all, whatever ran before it in this file.
   */
  it('keeps a count per strip, so a second one starts again at 1', async () => {
    const first = renderHook(() => useWorkspaces(), { wrapper })
    const second = renderHook(() => useWorkspaces(), { wrapper })

    let a: WorkspaceTab | undefined
    let b: WorkspaceTab | undefined
    await act(async () => {
      a = await first.result.current.open('Simulator')
    })
    await act(async () => {
      b = await second.result.current.open('Simulator')
    })

    expect(a?.displayName).toBe('Simulator 1')
    expect(b?.displayName).toBe('Simulator 1')
  })

  it('carries on from the saved count even when the saved tabs could not be reopened', async () => {
    enablePersistence()
    localStorage.setItem(
      'synapticlens.session',
      JSON.stringify({
        version: 1,
        tabs: [{ type: 'Simulator', displayName: 'Simulator 4' }],
        counters: { Simulator: 4 },
      }),
    )
    vi.mocked(Api.createWorkspace).mockRejectedValueOnce(new Error('the service is not answering'))
    vi.spyOn(console, 'error').mockImplementation(() => {})

    const { result } = renderHook(() => useWorkspaces(), { wrapper })
    await waitFor(() =>
      expect(getNotices()).toEqual([expect.objectContaining({ kind: 'sessionNotRestored' })]),
    )

    let opened: WorkspaceTab | undefined
    await act(async () => {
      opened = await result.current.open('Simulator')
    })
    expect(opened?.displayName).toBe('Simulator 5')
  })
})

describe('useWorkspaces rename', () => {
  it('renames a tab in place via the API without changing its id', async () => {
    const { result } = renderHook(() => useWorkspaces(), { wrapper })

    await act(async () => {
      await result.current.open('Simulator')
    })
    const id = result.current.tabs[0].workspaceId

    await act(async () => {
      await result.current.rename(id, 'My Sim')
    })

    expect(Api.renameWorkspace).toHaveBeenCalledWith(id, 'My Sim')
    expect(result.current.tabs[0]).toMatchObject({ workspaceId: id, displayName: 'My Sim' })
  })

  it('persists the new name when restore-on-launch is on', async () => {
    localStorage.setItem(
      'synapticlens.settings',
      JSON.stringify({ version: 1, common: { theme: 'system', restoreTabsOnLaunch: true } }),
    )
    const { result } = renderHook(() => useWorkspaces(), { wrapper })
    await act(async () => {}) // flush hydrate effect

    await act(async () => {
      await result.current.open('Receiver')
    })
    const id = result.current.tabs[0].workspaceId

    await act(async () => {
      await result.current.rename(id, 'Ward Feed')
    })

    await waitFor(() => {
      const saved = JSON.parse(localStorage.getItem('synapticlens.session')!)
      expect(saved.tabs.map((t: { displayName: string }) => t.displayName)).toEqual(['Ward Feed'])
    })
  })
})

describe('useWorkspaces persistence', () => {
  it('off by default: nothing restored and no session written', async () => {
    const { result } = renderHook(() => useWorkspaces(), { wrapper })
    await act(async () => {}) // flush hydrate effect

    expect(result.current.tabs).toHaveLength(0)
    expect(Api.createWorkspace).not.toHaveBeenCalled() // hydrate created nothing

    await act(async () => {
      await result.current.open('Simulator')
    })
    expect(localStorage.getItem('synapticlens.session')).toBeNull() // off = no save
  })

  it('on: restores saved layout (order + active + counters) and persists changes', async () => {
    enablePersistence()
    localStorage.setItem(
      'synapticlens.session',
      JSON.stringify({
        version: 1,
        tabs: [
          { type: 'Simulator', displayName: 'Simulator 1' },
          { type: 'Receiver', displayName: 'Receiver 1' },
        ],
        activeIndex: 1,
        counters: { Simulator: 1, Receiver: 1 },
      }),
    )

    const { result } = renderHook(() => useWorkspaces(), { wrapper })

    await waitFor(() => expect(result.current.tabs).toHaveLength(2))
    expect(result.current.tabs.map((t) => t.displayName)).toEqual(['Simulator 1', 'Receiver 1'])
    expect(result.current.activeId).toBe(result.current.tabs[1].workspaceId) // activeIndex 1

    // Numbering continues from the restored counters.
    await act(async () => {
      await result.current.open('Simulator')
    })
    expect(result.current.tabs.map((t) => t.displayName)).toEqual([
      'Simulator 1',
      'Receiver 1',
      'Simulator 2',
    ])

    await waitFor(() => {
      const saved = JSON.parse(localStorage.getItem('synapticlens.session')!)
      expect(saved.tabs.map((t: { displayName: string }) => t.displayName)).toEqual([
        'Simulator 1',
        'Receiver 1',
        'Simulator 2',
      ])
    })
  })

  it('says so when the saved tabs cannot be restored, rather than opening on an empty strip', async () => {
    // Re-creating each saved tab is a backend call. When it fails the user lands on the landing page with their
    // layout gone, and before this nothing said why.
    enablePersistence()
    localStorage.setItem(
      'synapticlens.session',
      JSON.stringify({ version: 1, tabs: [{ type: 'Simulator', displayName: 'Simulator 1' }] }),
    )
    vi.mocked(Api.createWorkspace).mockRejectedValueOnce(new Error('the service is not answering'))

    const { result } = renderHook(() => useWorkspaces(), { wrapper })

    await waitFor(() =>
      expect(getNotices()).toEqual([
        expect.objectContaining({
          kind: 'sessionNotRestored',
          detail: 'the service is not answering',
        }),
      ]),
    )
    expect(result.current.tabs).toEqual([])
  })

  /**
   * Every saved tab is a backend call, and they are made together. When one fails the ones that succeeded are
   * workspaces the backend holds and no tab lists, so nothing on screen can stop them; they are closed, and the
   * restore is reported as the failure it is.
   */
  it('closes the workspaces a partly failed restore re-created', async () => {
    enablePersistence()
    localStorage.setItem(
      'synapticlens.session',
      JSON.stringify({
        version: 1,
        tabs: [
          { type: 'Simulator', displayName: 'Simulator 1' },
          { type: 'Receiver', displayName: 'Receiver 1' },
        ],
      }),
    )
    vi.mocked(Api.createWorkspace)
      .mockResolvedValueOnce({
        workspaceId: 'restored',
        type: 'Simulator',
        displayName: 'Simulator 1',
      })
      .mockRejectedValueOnce(new Error('the service is not answering'))
    vi.spyOn(console, 'error').mockImplementation(() => {})

    const { result } = renderHook(() => useWorkspaces(), { wrapper })

    await waitFor(() => expect(Api.closeWorkspace).toHaveBeenCalledWith('restored'))
    expect(Api.closeWorkspace).toHaveBeenCalledTimes(1)
    expect(getNotices()).toEqual([
      expect.objectContaining({
        kind: 'sessionNotRestored',
        detail: 'the service is not answering',
      }),
    ])
    expect(result.current.tabs).toEqual([])
    expect(result.current.activeId).toBeNull()
  })

  /** A window that goes away mid-restore has no strip to put the re-created workspaces in. */
  it('closes what it re-created when the strip unmounts before the restore finishes', async () => {
    enablePersistence()
    localStorage.setItem(
      'synapticlens.session',
      JSON.stringify({ version: 1, tabs: [{ type: 'Simulator', displayName: 'Simulator 1' }] }),
    )
    let finish: (ws: WorkspaceTab) => void = () => {}
    vi.mocked(Api.createWorkspace).mockImplementationOnce(
      () =>
        new Promise<WorkspaceTab>((resolve) => {
          finish = resolve
        }),
    )

    const { unmount } = renderHook(() => useWorkspaces(), { wrapper })
    await waitFor(() => expect(Api.createWorkspace).toHaveBeenCalledTimes(1))
    unmount()
    await act(async () => {
      finish({ workspaceId: 'orphan', type: 'Simulator', displayName: 'Simulator 1' })
    })

    await waitFor(() => expect(Api.closeWorkspace).toHaveBeenCalledWith('orphan'))
  })

  /**
   * StrictMode mounts, unmounts and remounts on the first render. The restore is guarded so the second mount does
   * not repeat it, which means the first mount's restore is the only one — so its "unmounted" check must look at
   * whether the component is mounted *now*, not at whether a cleanup ever ran.
   *
   * `reactStrictMode`, not a `<StrictMode>` wrapper: the option puts StrictMode at the root, as `main.tsx` does, and
   * replays the mount effects; the same element passed as the wrapper does not, and this test passes against the bug.
   */
  it('restores under StrictMode, once', async () => {
    enablePersistence()
    localStorage.setItem(
      'synapticlens.session',
      JSON.stringify({
        version: 1,
        tabs: [
          { type: 'Simulator', displayName: 'Simulator 1' },
          { type: 'Receiver', displayName: 'Receiver 1' },
        ],
        activeIndex: 0,
      }),
    )
    const { result } = renderHook(() => useWorkspaces(), { wrapper, reactStrictMode: true })

    await waitFor(() => expect(result.current.tabs).toHaveLength(2))
    expect(result.current.activeId).toBe(result.current.tabs[0].workspaceId)
    expect(Api.createWorkspace).toHaveBeenCalledTimes(2)
    expect(Api.closeWorkspace).not.toHaveBeenCalled()
  })

  describe('when the saved session cannot be read', () => {
    // Opening on the landing page with the layout gone, and nothing said, reads as the app having forgotten.
    afterEach(() => {
      delete window.synapticLens
    })

    it('says so when the stored session is malformed', async () => {
      enablePersistence()
      localStorage.setItem('synapticlens.session', '{ not valid json')
      const reported = vi.spyOn(console, 'error').mockImplementation(() => {})

      const { result } = renderHook(() => useWorkspaces(), { wrapper })

      await waitFor(() =>
        expect(getNotices()).toEqual([expect.objectContaining({ kind: 'sessionNotRead' })]),
      )
      expect(result.current.tabs).toEqual([])
      expect(reported).toHaveBeenCalledWith(
        expect.stringContaining('reading the tab session failed'),
        expect.anything(),
      )
      reported.mockRestore()
    })

    it('says so when the Electron bridge rejects the read', async () => {
      window.synapticLens = {
        getSettingsSync: () => ({ version: 1, common: { restoreTabsOnLaunch: true } }),
        saveSettings: () => Promise.resolve({}),
        getSession: () => Promise.reject(new Error('ipc gone')),
        saveSession: () => Promise.resolve(),
        clearSession: () => Promise.resolve(),
      } as unknown as Window['synapticLens']
      const reported = vi.spyOn(console, 'error').mockImplementation(() => {})

      const { result } = renderHook(() => useWorkspaces(), { wrapper })

      await waitFor(() =>
        expect(getNotices()).toEqual([
          expect.objectContaining({ kind: 'sessionNotRead', detail: 'ipc gone' }),
        ]),
      )
      expect(result.current.tabs).toEqual([])
      reported.mockRestore()
    })
  })

  it('drops restored tabs whose type this build no longer ships', async () => {
    enablePersistence()
    localStorage.setItem(
      'synapticlens.session',
      JSON.stringify({
        version: 1,
        // An Analyzer tab saved by an older build sits alongside a still-valid Simulator tab.
        tabs: [
          { type: 'Analyzer', displayName: 'Analyzer 1' },
          { type: 'Simulator', displayName: 'Simulator 1' },
        ],
        activeIndex: 0,
        counters: { Analyzer: 1, Simulator: 1 },
      }),
    )

    const { result } = renderHook(() => useWorkspaces(), { wrapper })

    await waitFor(() => expect(result.current.tabs).toHaveLength(1))
    expect(result.current.tabs.map((t) => t.type)).toEqual(['Simulator'])
  })

  it('clears the saved session when the toggle is turned off', async () => {
    enablePersistence()
    localStorage.setItem(
      'synapticlens.session',
      JSON.stringify({
        version: 1,
        tabs: [{ type: 'Receiver', displayName: 'Receiver 1' }],
        activeIndex: 0,
        counters: { Receiver: 1 },
      }),
    )

    // Both hooks share one SettingsProvider, so toggling the setting drives the workspace effect.
    const { result } = renderHook(() => ({ ws: useWorkspaces(), settings: useSettings() }), {
      wrapper,
    })

    await waitFor(() => expect(result.current.ws.tabs).toHaveLength(1))
    expect(localStorage.getItem('synapticlens.session')).not.toBeNull()

    await act(async () => {
      result.current.settings.setRestoreTabsOnLaunch(false)
    })
    await waitFor(() => expect(localStorage.getItem('synapticlens.session')).toBeNull())
  })
})

/**
 * A launch that brings nothing back writes nothing back. The saved session is what the user would get on a retry,
 * so it stays as it was until they change the strip themselves — overwriting it with an empty one a render after
 * saying it could not be reopened would lose the very layout the notice is about.
 */
describe('useWorkspaces leaves the saved session alone after a restore that brought nothing back', () => {
  /** Lets the restore run to the end. Nothing in it is timed, so one macrotask is past every promise it awaits. */
  const settle = () =>
    act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 0))
    })

  const savedSession = JSON.stringify({
    version: 1,
    tabs: [{ type: 'Simulator', displayName: 'Simulator 1' }],
    activeIndex: 0,
    counters: { Simulator: 1 },
  })

  it('when the session could not be read', async () => {
    enablePersistence()
    localStorage.setItem('synapticlens.session', '{ not valid json')
    vi.spyOn(console, 'error').mockImplementation(() => {})

    renderHook(() => useWorkspaces(), { wrapper })
    await waitFor(() =>
      expect(getNotices()).toEqual([expect.objectContaining({ kind: 'sessionNotRead' })]),
    )
    await settle()

    expect(localStorage.getItem('synapticlens.session')).toBe('{ not valid json')
  })

  it('when the saved tabs could not be re-created', async () => {
    enablePersistence()
    localStorage.setItem('synapticlens.session', savedSession)
    vi.mocked(Api.createWorkspace).mockRejectedValueOnce(new Error('the service is not answering'))
    vi.spyOn(console, 'error').mockImplementation(() => {})

    renderHook(() => useWorkspaces(), { wrapper })
    await waitFor(() =>
      expect(getNotices()).toEqual([expect.objectContaining({ kind: 'sessionNotRestored' })]),
    )
    await settle()

    expect(localStorage.getItem('synapticlens.session')).toBe(savedSession)
  })

  it('when every saved tab was of a type this build no longer ships', async () => {
    enablePersistence()
    const retired = JSON.stringify({
      version: 1,
      tabs: [{ type: 'Analyzer', displayName: 'Analyzer 1' }],
      activeIndex: 0,
      counters: { Analyzer: 1 },
    })
    localStorage.setItem('synapticlens.session', retired)

    renderHook(() => useWorkspaces(), { wrapper })
    await settle()

    expect(Api.createWorkspace).not.toHaveBeenCalled()
    expect(localStorage.getItem('synapticlens.session')).toBe(retired)
  })

  it('until the user opens a tab, which saves the strip they now have', async () => {
    enablePersistence()
    localStorage.setItem('synapticlens.session', savedSession)
    vi.mocked(Api.createWorkspace).mockRejectedValueOnce(new Error('the service is not answering'))
    vi.spyOn(console, 'error').mockImplementation(() => {})

    const { result } = renderHook(() => useWorkspaces(), { wrapper })
    await waitFor(() =>
      expect(getNotices()).toEqual([expect.objectContaining({ kind: 'sessionNotRestored' })]),
    )
    await settle()
    let opened: WorkspaceTab | undefined
    await act(async () => {
      opened = await result.current.open('Receiver')
    })

    await waitFor(() => {
      const saved = JSON.parse(localStorage.getItem('synapticlens.session')!)
      expect(saved.tabs).toEqual([{ type: 'Receiver', displayName: opened?.displayName }])
    })
  })

  it('until the user turns restoring off, which clears it', async () => {
    enablePersistence()
    localStorage.setItem('synapticlens.session', savedSession)
    vi.mocked(Api.createWorkspace).mockRejectedValueOnce(new Error('the service is not answering'))
    vi.spyOn(console, 'error').mockImplementation(() => {})

    const { result } = renderHook(() => ({ ws: useWorkspaces(), settings: useSettings() }), {
      wrapper,
    })
    await waitFor(() =>
      expect(getNotices()).toEqual([expect.objectContaining({ kind: 'sessionNotRestored' })]),
    )
    await settle()
    await act(async () => {
      result.current.settings.setRestoreTabsOnLaunch(false)
    })

    await waitFor(() => expect(localStorage.getItem('synapticlens.session')).toBeNull())
  })

  /** Turning restoring on is a request to keep what is open now, so it saves without waiting for a tab change. */
  it('but saves the open strip as soon as restoring is turned on', async () => {
    const { result } = renderHook(() => ({ ws: useWorkspaces(), settings: useSettings() }), {
      wrapper,
    })
    await settle()
    await act(async () => {
      await result.current.ws.open('Generator')
    })
    expect(localStorage.getItem('synapticlens.session')).toBeNull()

    await act(async () => {
      result.current.settings.setRestoreTabsOnLaunch(true)
    })

    await waitFor(() => {
      const saved = JSON.parse(localStorage.getItem('synapticlens.session')!)
      expect(saved.tabs.map((t: { type: string }) => t.type)).toEqual(['Generator'])
    })
  })
})

/**
 * Closing a tab: the tab goes, and something sensible stays selected.
 *
 * These identify tabs by the id `open` hands back rather than by display name: what is being closed is an
 * identity, not a label.
 */
describe('useWorkspaces close', () => {
  /** Opens `types` in order, returning the hook and the ids in the order they were created. */
  const openTabs = async (types: string[]) => {
    const rendered = renderHook(() => useWorkspaces(), { wrapper })
    const ids: string[] = []
    for (const type of types) {
      await act(async () => {
        ids.push((await rendered.result.current.open(type)).workspaceId)
      })
    }
    return { result: rendered.result, ids }
  }

  it('removes the tab and tells the backend', async () => {
    const { result, ids } = await openTabs(['Simulator', 'Receiver'])

    await act(async () => {
      await result.current.close(ids[0])
    })

    expect(Api.closeWorkspace).toHaveBeenCalledWith(ids[0])
    expect(result.current.tabs.map((t) => t.workspaceId)).toEqual([ids[1]])
  })

  /**
   * Closing a tab that is not the active one must not move the selection. The active tab is where the user is
   * working; shutting something else down is not a reason to relocate them.
   */
  it('leaves the selection alone when the closed tab was not active', async () => {
    const { result, ids } = await openTabs(['Simulator', 'Receiver', 'Generator'])
    expect(result.current.activeId).toBe(ids[2])

    await act(async () => {
      await result.current.close(ids[0])
    })

    expect(result.current.activeId).toBe(ids[2])
  })

  it('selects another tab when the active one is closed', async () => {
    const { result, ids } = await openTabs(['Simulator', 'Receiver', 'Generator'])

    await act(async () => {
      await result.current.close(ids[2])
    })

    // The rightmost tab was active, so there is no right-hand neighbour and the one to its left takes over.
    // The general rule is pinned by the neighbour cases further down; this is the end-of-strip fallback.
    expect(result.current.activeId).toBe(ids[1])
    expect(result.current.tabs.map((t) => t.workspaceId)).toEqual([ids[0], ids[1]])
  })

  it('leaves nothing selected when the last tab is closed', async () => {
    const { result, ids } = await openTabs(['Simulator'])

    await act(async () => {
      await result.current.close(ids[0])
    })

    expect(result.current.tabs).toEqual([])
    expect(result.current.activeId).toBeNull()
  })

  /**
   * The API call comes first and its failure stops the local update, so a workspace the backend still holds does
   * not vanish from the strip. The opposite order would drop the tab and leak the workspace, with nothing on
   * screen to say so.
   */
  it('keeps the tab when the backend refuses to close it', async () => {
    const { result, ids } = await openTabs(['Simulator', 'Receiver'])
    vi.mocked(Api.closeWorkspace).mockRejectedValueOnce(new Error('nope'))

    await act(async () => {
      await expect(result.current.close(ids[1])).rejects.toThrow('nope')
    })

    expect(result.current.tabs.map((t) => t.workspaceId)).toEqual(ids)
    expect(result.current.activeId).toBe(ids[1])
  })
})

describe('useWorkspaces close — which tab takes over', () => {
  const openTabs = async (types: string[]) => {
    const rendered = renderHook(() => useWorkspaces(), { wrapper })
    const ids: string[] = []
    for (const type of types) {
      await act(async () => {
        ids.push((await rendered.result.current.open(type)).workspaceId)
      })
    }
    return { result: rendered.result, ids }
  }

  /**
   * Four tabs with a *middle* one active is the only arrangement that tells the two rules apart.
   *
   * With three tabs, or with the last one active, "the tab to the right" and "the last remaining tab" are the
   * same tab, so a test built on either would pass against both implementations. Closing the second of four is
   * where they diverge: the neighbour is the third, the last remaining is the fourth.
   */
  it('hands over to the tab on the right, not the far end of the strip', async () => {
    const { result, ids } = await openTabs(['Simulator', 'Receiver', 'Generator', 'Validator'])
    await act(async () => {
      result.current.setActiveId(ids[1])
    })

    await act(async () => {
      await result.current.close(ids[1])
    })

    expect(result.current.activeId).toBe(ids[2])
  })

  /** Closing the rightmost tab has no right-hand neighbour, so it falls back to the one on the left. */
  it('falls back to the left when the closed tab was the rightmost', async () => {
    const { result, ids } = await openTabs(['Simulator', 'Receiver', 'Generator'])

    await act(async () => {
      await result.current.close(ids[2])
    })

    expect(result.current.activeId).toBe(ids[1])
  })
})

describe('useWorkspaces open with a source', () => {
  it('carries the source onto the tab it opened', async () => {
    const { result } = renderHook(() => useWorkspaces(), { wrapper })

    await act(async () => {
      await result.current.open('Validator', 'src-42')
    })

    expect(result.current.tabs).toHaveLength(1)
    expect(result.current.tabs[0].initialSourceId).toBe('src-42')
  })

  it('leaves the field absent when opened without one', async () => {
    const { result } = renderHook(() => useWorkspaces(), { wrapper })

    await act(async () => {
      await result.current.open('Simulator')
    })

    expect(result.current.tabs[0].initialSourceId).toBeUndefined()
  })

  /**
   * The saved layout is deliberately (type, displayName) only, and the source must not creep in.
   *
   * Restoring one would be a lie: `ImportRegistry` is in-memory, so the id a tab was opened with does not exist
   * in the backend on the next launch. A tab claiming a source it cannot load is worse than a tab with none —
   * the same reason backend stream and receiver state is not restored either.
   */
  it('does not persist the source into the saved session', async () => {
    enablePersistence()
    const { result } = renderHook(() => useWorkspaces(), { wrapper })
    await act(async () => {}) // flush hydrate

    await act(async () => {
      await result.current.open('Validator', 'src-42')
    })

    await waitFor(() => expect(localStorage.getItem('synapticlens.session')).not.toBeNull())
    const saved = localStorage.getItem('synapticlens.session') ?? ''
    expect(saved).not.toContain('src-42')
    expect(saved).not.toContain('initialSourceId')
  })
})
