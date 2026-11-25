// Where the app keeps its per-user state, and the two folders beneath it. Kept as a thin CommonJS module with
// no static Electron dependency so it stays unit-testable in plain Node (see appPaths.test.ts) — the same
// pattern as apiLauncher.cjs and settingsStore.cjs.
//
// **This exists because the rule was stated twice.** main.cjs derived it for the product and
// smoke/fixtures/app.ts mirrored it to isolate the app under test, with nothing enforcing the mirror. The
// dangerous failure was never a broken test: it was main.cjs changing the rule, the fixture isolating a
// directory the app no longer used, and the app reading the developer's real config while the suite went green
// against it.

const path = require('node:path')

/** The folder name used under %LOCALAPPDATA%, which is per-application rather than per-user there. */
const WINDOWS_APP_FOLDER = 'SynapticLens'

/**
 * Resolve the config directory and the folders derived from it.
 *
 * `isWindows` is a parameter rather than a read of `process.platform`, for the reason `apiLauncher.cjs` and
 * `CertificateSources.For` give: the branch worth testing is always the one for the platform the test is not
 * running on.
 *
 * @param {{ isWindows: boolean, localAppData?: string, userData: string }} opts
 *   `localAppData` is %LOCALAPPDATA% and may be absent even on Windows; `userData` is Electron's own
 *   `app.getPath('userData')`, which is the fallback and the answer everywhere else.
 * @returns {{ configDir: string, libraryDir: string, certificatesDir: string }}
 */
function resolveAppPaths({ isWindows, localAppData, userData }) {
  // Windows keeps per-application state under %LOCALAPPDATA%, so the app owns a named folder there. Everywhere
  // else Electron's userData is already per-application, and nesting another folder inside it would be wrong.
  // The `localAppData &&` guard is not decoration: the variable can be absent, and falling back to userData is
  // what keeps the app working rather than joining onto undefined.
  const configDir =
    isWindows && localAppData ? path.join(localAppData, WINDOWS_APP_FOLDER) : userData

  return {
    configDir,
    libraryDir: path.join(configDir, 'messages'),
    certificatesDir: path.join(configDir, 'certificates'),
  }
}

module.exports = { resolveAppPaths }
