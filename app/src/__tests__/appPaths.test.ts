// @vitest-environment node
import { describe, it, expect } from 'vitest'
import path from 'node:path'
import { resolveAppPaths } from '../../electron/appPaths.cjs'

// Where the app keeps its state, in plain Node with no Electron — the same testable-seam pattern as
// apiLauncher.test.ts and settingsStore.test.ts.
//
// The rule has one statement, read by main.cjs and by the smoke fixture that isolates the app under test, so no
// copy can drift. These cases pin it on both platforms from either one, since the branch worth testing is the one
// the test machine is not.

describe('resolveAppPaths', () => {
  it('puts config under a named folder in LOCALAPPDATA on Windows', () => {
    const paths = resolveAppPaths({
      isWindows: true,
      localAppData: path.join('C:', 'Users', 'someone', 'AppData', 'Local'),
      userData: path.join('C:', 'elsewhere'),
    })

    expect(paths.configDir).toBe(
      path.join('C:', 'Users', 'someone', 'AppData', 'Local', 'SynapticLens'),
    )
    expect(paths.libraryDir).toBe(path.join(paths.configDir, 'messages'))
    expect(paths.certificatesDir).toBe(path.join(paths.configDir, 'certificates'))
  })

  // A real branch in the product: main.cjs guards on `process.platform === 'win32' && process.env.LOCALAPPDATA`,
  // so an unset variable falls through to userData rather than joining onto undefined. Reachable from any machine.
  it('falls back to userData on Windows when LOCALAPPDATA is not set', () => {
    const paths = resolveAppPaths({
      isWindows: true,
      localAppData: undefined,
      userData: path.join('C:', 'electron-user-data'),
    })

    expect(paths.configDir).toBe(path.join('C:', 'electron-user-data'))
    expect(paths.libraryDir).toBe(path.join('C:', 'electron-user-data', 'messages'))
  })

  // Electron's userData is already per-application off Windows, so nesting another named folder inside it would
  // be wrong. LOCALAPPDATA is passed deliberately to prove it is ignored rather than merely absent.
  it('uses userData itself elsewhere, ignoring LOCALAPPDATA even when set', () => {
    const paths = resolveAppPaths({
      isWindows: false,
      localAppData: '/should/be/ignored',
      userData: '/home/someone/.config/SynapticLens',
    })

    expect(paths.configDir).toBe('/home/someone/.config/SynapticLens')
    expect(paths.libraryDir).toBe(path.join('/home/someone/.config/SynapticLens', 'messages'))
    expect(paths.certificatesDir).toBe(
      path.join('/home/someone/.config/SynapticLens', 'certificates'),
    )
  })
})
