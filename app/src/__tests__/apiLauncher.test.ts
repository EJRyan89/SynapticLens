// @vitest-environment node
import { describe, it, expect, beforeEach, afterEach } from 'vitest'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { resolveApiLauncher } from '../../electron/apiLauncher.cjs'

// Exercises how the Electron main process decides what to spawn for the .NET API, in plain Node (no Electron) —
// the same testable-seam pattern as settingsStore.test.ts. The point of the change under test: in dev, spawn the
// apphost exe (uniquely named `SynapticLens.Api.exe`) so a `processName` debugger attach needs no manual pick,
// falling back to `dotnet <dll>` only when the apphost isn't present.

// The apphost's basename is platform-specific: `SynapticLens.Api.exe` on Windows (dev + CI-on-Windows), bare
// `SynapticLens.Api` elsewhere (CI-on-Linux). Compute it the same way so this test passes on any runner.
const appHostName = process.platform === 'win32' ? 'SynapticLens.Api.exe' : 'SynapticLens.Api'
const devOutDir = ['src', 'SynapticLens.Api', 'bin', 'Debug', 'net10.0']

let repoRoot: string
beforeEach(() => {
  repoRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'sl-launcher-'))
})
afterEach(() => {
  fs.rmSync(repoRoot, { recursive: true, force: true })
})

function makeAppHost(): string {
  const dir = path.join(repoRoot, ...devOutDir)
  fs.mkdirSync(dir, { recursive: true })
  const exe = path.join(dir, appHostName)
  fs.writeFileSync(exe, '')
  return exe
}

const isWindows = process.platform === 'win32'

describe('resolveApiLauncher', () => {
  it('spawns the apphost exe directly when the dev build has produced it', () => {
    const exe = makeAppHost()
    const { command, args } = resolveApiLauncher({ isPackaged: false, isWindows, repoRoot })
    expect(command).toBe(exe)
    expect(args).toEqual([])
  })

  it('falls back to `dotnet <dll>` when the apphost is absent', () => {
    const { command, args } = resolveApiLauncher({ isPackaged: false, isWindows, repoRoot })
    expect(command).toBe('dotnet')
    expect(args).toEqual([path.join(repoRoot, ...devOutDir, 'SynapticLens.Api.dll')])
  })

  /**
   * Both platforms, and the second one is why this is a Theory-shaped pair rather than one case.
   *
   * A packaged branch that hardcodes `SynapticLens.Api.exe` has a packaged Linux app spawn a file that does not
   * exist and never start. A test asserting the hardcoded name would be a lock rather than a guard: it would pass
   * on a Linux runner precisely because the branch ignored the platform.
   */
  it.each([
    [true, 'SynapticLens.Api.exe'],
    [false, 'SynapticLens.Api'],
  ])(
    'uses the bundled apphost under resources/api when packaged (windows=%s)',
    (windows, expected) => {
      const resourcesPath = path.join(repoRoot, 'resources-root')

      const { command, args } = resolveApiLauncher({
        isPackaged: true,
        isWindows: windows,
        resourcesPath,
      })

      expect(command).toBe(path.join(resourcesPath, 'api', expected))
      expect(args).toEqual([])
    },
  )
})
