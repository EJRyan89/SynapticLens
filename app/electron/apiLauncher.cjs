// Decides how the Electron main process launches the .NET API. Kept as a thin CommonJS module with no static
// Electron dependency so it stays unit-testable in plain Node (see apiLauncher.test.ts) — the same pattern as
// settingsStore.cjs.
//
// In dev we prefer the **apphost** (`SynapticLens.Api.exe`) over `dotnet <SynapticLens.Api.dll>`: the apphost is
// a uniquely-named process, so a `processName` debugger attach finds it with no manual process pick — whereas
// every `dotnet` invocation shares the name `dotnet`. Falls back to `dotnet <dll>` when the apphost isn't there
// (e.g. a non-Windows build with UseAppHost off). Mirrors ResolveWorkerLauncher in SynapticLens.Api/Program.cs.

const fs = require('node:fs')
const path = require('node:path')

/**
 * Resolve the command + args to spawn for the .NET API.
 *
 * `isWindows` is a parameter rather than a read of `process.platform`, for the reason
 * `WorkerLauncherResolver` and `CertificateSources.For` give: the branch worth testing is always the one for
 * the platform the test is not running on. It was read from the module before, and *only in the dev branch* —
 * the packaged branch hardcoded `SynapticLens.Api.exe`, so a packaged Linux app tried to spawn a file that does
 * not exist and never started. The test that covered it asserted the hardcoded name, which made it a lock
 * rather than a guard.
 *
 * Packaged, the API is under `resourcesPath`; otherwise it is the build output under `repoRoot`. Each is required
 * on its own branch, so a call cannot leave out the one its branch reads.
 *
 * @param {{ isPackaged: true, isWindows: boolean, resourcesPath: string, repoRoot?: string }
 *   | { isPackaged: false, isWindows: boolean, resourcesPath?: string, repoRoot: string }} opts
 * @returns {{ command: string, args: string[] }}
 */
function resolveApiLauncher({ isPackaged, isWindows, resourcesPath, repoRoot }) {
  // `SynapticLens.Api.exe` on Windows, bare `SynapticLens.Api` elsewhere — a self-contained publish writes one
  // or the other, and both branches below need the same answer.
  const appHostName = isWindows ? 'SynapticLens.Api.exe' : 'SynapticLens.Api'

  if (isPackaged) {
    // Bundled self-contained publish under resources/api.
    return { command: path.join(resourcesPath, 'api', appHostName), args: [] }
  }

  const outDir = path.join(repoRoot, 'src', 'SynapticLens.Api', 'bin', 'Debug', 'net10.0')
  const appHost = path.join(outDir, appHostName)
  if (fs.existsSync(appHost)) {
    return { command: appHost, args: [] }
  }

  // No apphost (e.g. UseAppHost off): fall back to the framework-dependent DLL via `dotnet`.
  return { command: 'dotnet', args: [path.join(outDir, 'SynapticLens.Api.dll')] }
}

module.exports = { resolveApiLauncher }
