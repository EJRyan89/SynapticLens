// @vitest-environment node
import { describe, it, expect, vi } from 'vitest'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { compileFunction } from 'node:vm'
import type { SynapticLensBridge } from '../global.js'

// The renderer reaches the main process only through what preload.cjs hands `exposeInMainWorld`, and it knows that
// surface only as `SynapticLensBridge` in global.d.ts. `typecheck` holds the object's declared shape to the
// interface; this holds what is actually exposed at runtime to the same list, so a member added on one side and not
// the other fails here rather than as `undefined is not a function` in the window.

/** Every member of the bridge. A `Record` over its keys, so the compiler refuses a missing or an extra one. */
const BRIDGE_MEMBERS: Record<keyof SynapticLensBridge, true> = {
  getBackendPort: true,
  getApiToken: true,
  getApiState: true,
  onApiState: true,
  relaunch: true,
  onPersistFailed: true,
  getReadFailures: true,
  getSettingsSync: true,
  saveSettings: true,
  getSession: true,
  saveSession: true,
  clearSession: true,
  pickDirectory: true,
  pickSaveFile: true,
  pickOpenFile: true,
  saveThemeFile: true,
  openThemeFile: true,
  openPath: true,
  showItem: true,
}

/** Run preload.cjs with a fake `electron`, and return what it exposed under which name. */
function loadPreload() {
  const exposeInMainWorld = vi.fn()
  const electron = {
    contextBridge: { exposeInMainWorld },
    ipcRenderer: { invoke: vi.fn(), sendSync: vi.fn(), on: vi.fn(), removeListener: vi.fn() },
  }
  const source = readFileSync(
    fileURLToPath(new URL('../../electron/preload.cjs', import.meta.url)),
    'utf8',
  )
  const fakeRequire = (id: string) => {
    if (id === 'electron') return electron
    throw new Error(`preload.cjs required ${id}, which this test does not provide`)
  }
  compileFunction(source, ['require'])(fakeRequire)
  expect(exposeInMainWorld).toHaveBeenCalledTimes(1)
  const [name, bridge] = exposeInMainWorld.mock.calls[0] as [string, Record<string, unknown>]
  return { name, bridge }
}

describe('the preload bridge', () => {
  it('is exposed as window.synapticLens', () => {
    expect(loadPreload().name).toBe('synapticLens')
  })

  it('exposes exactly the members global.d.ts declares, each a function', () => {
    const { bridge } = loadPreload()
    expect(Object.keys(bridge).sort()).toEqual(Object.keys(BRIDGE_MEMBERS).sort())
    for (const [member, value] of Object.entries(bridge)) {
      expect(typeof value, member).toBe('function')
    }
  })
})
