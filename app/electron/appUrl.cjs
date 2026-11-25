// Which page is the app's own. Kept as a thin CommonJS module with no static Electron dependency so it stays
// unit-testable in plain Node (see appUrl.test.ts) — the same pattern as apiLauncher.cjs and appPaths.cjs.
//
// The answer matters beyond the first load: everything windowSecurity.cjs enforces is measured against it — the
// only page the window may show, and the only one the main process answers, the API token included.

const path = require('node:path')
const { pathToFileURL } = require('node:url')

/**
 * Resolve the URL of the app's own page: the Vite server in development, the built `index.html` otherwise.
 *
 * **`ELECTRON_RENDERER_URL` is honoured only when the app is not packaged.** In the shipped executable it would
 * hand the preload bridge and the token to whatever page the environment names, which is the same takeover through
 * the environment that the fuses refuse for `ELECTRON_RUN_AS_NODE` and `NODE_OPTIONS` — docs/reference/design.md
 * (*Security model*) has why that is in scope.
 *
 * @param {{ isPackaged: boolean, rendererUrl?: string, electronDir: string }} opts
 *   `rendererUrl` is `ELECTRON_RENDERER_URL`; `electronDir` is the directory holding main.cjs, which the built
 *   page sits beside under `dist/`.
 * @returns {string}
 */
function resolveAppUrl({ isPackaged, rendererUrl, electronDir }) {
  if (!isPackaged && rendererUrl) return rendererUrl
  return pathToFileURL(path.join(electronDir, '..', 'dist', 'index.html')).href
}

module.exports = { resolveAppUrl }
