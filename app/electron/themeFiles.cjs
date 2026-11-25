// Theme export and import through the OS's own Save and Open dialogs.
//
// Kept free of any *static* Electron dependency, like settingsStore.cjs and apiLauncher.cjs: main.cjs passes in
// `dialog`, `fs` and the window, so the handlers are unit-tested in plain Node with a fake dialog.
//
// **The renderer never names a path.** It supplies the file's contents and a suggested name; the path comes only
// from a dialog the user answered. The suggested name is reduced to a bare file name before it is offered, so no
// value the renderer sends can point the default location outside `defaultDir`.
//
// Parsing stays in the renderer's `parseThemeFile`: the untrusted-input rules for a theme live in one place, and
// this module only bounds how much it will read or write.

const path = require('node:path')

// A real theme file is under 2 KiB — eighteen `#rrggbb` values and a name. The cap is generous by an order of
// magnitude and exists so that choosing the wrong file cannot read an arbitrary amount into memory.
const MAX_THEME_FILE_BYTES = 64 * 1024

const DEFAULT_FILE_STEM = 'synapticlens-theme'
const MAX_STEM_LENGTH = 80
const JSON_FILTERS = [{ name: 'JSON', extensions: ['json'] }]

// Characters no common file system accepts in a name. The path separators are among them, and removing those is
// what keeps a suggested name from being a path. Control characters are dropped separately, by code point.
const FORBIDDEN = new Set(['<', '>', ':', '"', '/', '\\', '|', '?', '*'])
const FIRST_PRINTABLE = 0x20
const WINDOWS_DEVICE_NAME = /^(con|prn|aux|nul|com[1-9]|lpt[1-9])$/i

// The subsets of Electron's `dialog` and of `node:fs` the handlers use — structural, so a test can pass a fake, and
// checked against the real ones where main.cjs passes them in.

/**
 * @typedef {{
 *   showSaveDialog(...args: unknown[]): Promise<{ canceled: boolean, filePath?: string }>,
 *   showOpenDialog(...args: unknown[]): Promise<{ canceled: boolean, filePaths: string[] }>,
 * }} ThemeFileDialog
 */

/**
 * @typedef {{
 *   promises: {
 *     stat(path: string): Promise<{ size: number }>,
 *     readFile(path: string, encoding: 'utf8'): Promise<string>,
 *     writeFile(path: string, data: string, encoding: 'utf8'): Promise<void>,
 *   },
 * }} ThemeFileSystem
 */

/**
 * Reduce a theme's name to a file name that is safe to offer on any OS, ending `.json`.
 *
 * @param {unknown} name Whatever the renderer sent.
 * @returns {string}
 */
function safeThemeFileName(name) {
  const stem = Array.from(String(name ?? '').replace(/\.json$/i, ''))
    // `Array.from` over a string yields whole code points, so none is empty.
    .filter(
      (ch) => !FORBIDDEN.has(ch) && /** @type {number} */ (ch.codePointAt(0)) >= FIRST_PRINTABLE,
    )
    .join('')
    .slice(0, MAX_STEM_LENGTH)
    // Windows refuses a name ending in a dot or space, and a leading dot is a hidden file elsewhere.
    .replace(/^[.\s]+|[.\s]+$/g, '')
  const usable = stem && !WINDOWS_DEVICE_NAME.test(stem) ? stem : DEFAULT_FILE_STEM
  return `${usable}.json`
}

/**
 * A dialog's arguments: parented to the window when there is one.
 *
 * @param {unknown} window
 * @param {object} options
 */
function withWindow(window, options) {
  return window ? [window, options] : [options]
}

/**
 * Ask where to save, then write. Refuses unsuitable contents before a dialog ever opens.
 *
 * @param {object} opts
 * @param {ThemeFileDialog} opts.dialog
 * @param {ThemeFileSystem} opts.fs
 * @param {unknown} opts.window The window to parent the dialog to, if there is one.
 * @param {string} opts.defaultDir
 * @param {unknown} opts.suggestedName Whatever the renderer sent; reduced to a bare file name.
 * @param {unknown} opts.contents Whatever the renderer sent; refused unless a string within the cap.
 * @returns {Promise<{ saved: boolean }>}
 */
async function saveThemeFile({ dialog, fs, window, defaultDir, suggestedName, contents }) {
  if (typeof contents !== 'string' || Buffer.byteLength(contents, 'utf8') > MAX_THEME_FILE_BYTES) {
    throw new Error('Theme file contents must be a string no larger than 64 KiB.')
  }
  const result = await dialog.showSaveDialog(
    ...withWindow(window, {
      defaultPath: path.join(defaultDir, safeThemeFileName(suggestedName)),
      filters: JSON_FILTERS,
    }),
  )
  if (result.canceled || !result.filePath) return { saved: false }
  await fs.promises.writeFile(result.filePath, contents, 'utf8')
  return { saved: true }
}

/**
 * Ask which file to open, then read it — unless it is larger than any theme could be.
 *
 * @param {object} opts
 * @param {ThemeFileDialog} opts.dialog
 * @param {ThemeFileSystem} opts.fs
 * @param {unknown} opts.window The window to parent the dialog to, if there is one.
 * @returns {Promise<{ fileName: string, text: string } | null>}
 */
async function openThemeFile({ dialog, fs, window }) {
  const result = await dialog.showOpenDialog(
    ...withWindow(window, { properties: ['openFile'], filters: JSON_FILTERS }),
  )
  if (result.canceled || result.filePaths.length === 0) return null
  const filePath = result.filePaths[0]
  const { size } = await fs.promises.stat(filePath)
  if (size > MAX_THEME_FILE_BYTES) {
    throw new Error('That file is larger than any theme file could be.')
  }
  return { fileName: path.basename(filePath), text: await fs.promises.readFile(filePath, 'utf8') }
}

module.exports = { MAX_THEME_FILE_BYTES, safeThemeFileName, saveThemeFile, openThemeFile }
