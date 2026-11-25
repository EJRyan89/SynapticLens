// What the main process does when startup throws: say so, then quit.
//
// Kept free of any *static* Electron dependency, like themeFiles.cjs: main.cjs passes in `dialog` and `app`, so
// this is unit-tested in plain Node with fakes.
//
// **The alternative is a process with no window.** Startup awaits the settings stores before any window exists,
// and electron-store rethrows anything about its folder — a permission error, a file locked by a scanner or a
// sync client, a read-only disk. Unhandled, that leaves the app running with nothing on screen and nothing said.
// Carrying on with in-memory defaults would be worse: every settings handler would need a no-store path, and
// the user would find out their changes were never saved only after losing them.
//
// **English, not i18n.** The language is itself a setting, and reading settings is what may have failed, so no
// translation can be chosen here.

const TITLE = 'SynapticLens could not start'

/**
 * The dialog's title and body, naming the error and the folder the settings live in.
 *
 * @param {unknown} error Whatever startup threw.
 * @param {string} configDir
 */
function startupFailureMessage(error, configDir) {
  const reason = error instanceof Error ? error.message : String(error)
  return {
    title: TITLE,
    detail: `${reason}\n\nSettings are kept in:\n${configDir}\n\nCheck that this folder can be read and written, then start the app again.`,
  }
}

/**
 * Logs the failure, shows it in a native error box, and exits with a failure code.
 *
 * @param {object} opts
 * @param {{ showErrorBox(title: string, content: string): void }} opts.dialog Electron's `dialog`, or a fake.
 * @param {{ exit(code: number): void }} opts.app Electron's `app`, or a fake.
 * @param {(...args: unknown[]) => void} opts.log
 * @param {unknown} opts.error Whatever startup threw.
 * @param {string} opts.configDir Where the settings live, which the message names.
 */
function reportStartupFailure({ dialog, app, log, error, configDir }) {
  log('Startup failed:', error)
  const { title, detail } = startupFailureMessage(error, configDir)
  dialog.showErrorBox(title, detail)
  app.exit(1)
}

module.exports = { reportStartupFailure }
