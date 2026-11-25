import { describe, it, expect } from 'vitest'
import store from '../../electron/settingsStore.cjs'
import { DEFAULT_SETTINGS } from '../settings/settingsDefaults.js'

// The settings defaults exist twice: the renderer's typed DEFAULT_SETTINGS, and the Electron main process's
// SETTINGS_DEFAULTS, which seeds a fresh settings.json. The store is CommonJS and cannot import renderer modules,
// so its copy is hand-written literals. Nothing but this test holds the two together.
//
// The whole object, not a slice: a slice guard only covers the keys someone thought to list, and that is how a
// key present on one side alone went unnoticed. `libraryPath` is '' on both sides because createStores fills the
// machine-dependent value into a clone, never into SETTINGS_DEFAULTS itself.
describe('settings defaults parity', () => {
  it('keeps the electron-store defaults identical to the renderer defaults', () => {
    // toStrictEqual rather than toEqual: a key present as `undefined` on one side is still drift.
    expect(store.SETTINGS_DEFAULTS).toStrictEqual(DEFAULT_SETTINGS)
  })
})
