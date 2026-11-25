// What keeps the main window showing the app's own page, and only the app's own page asking the main process for
// anything.
//
// **Why it matters.** The preload bridge is handed to whatever page the window shows: the API's token, the settings
// and session stores, the native dialogs, and opening a folder. So a page that is not the app's — reached by a link,
// by a redirect, or by the user dropping a file onto the window, which Electron navigates to by default — would hold
// all of it. The renderer also displays bytes that arrive from network peers, so "nothing in the UI links out" is
// a property of today's code rather than a guarantee. These functions make it one.
//
// Kept free of any *static* Electron dependency, like startupFailure.cjs: each takes the Electron object it acts
// on as an argument, so all of it is unit-tested in plain Node with fakes. docs/reference/design.md (*Security
// model*) has what each check defends against.

const { fileURLToPath } = require('node:url')
const path = require('node:path')

// The Electron objects below are typed by the members each function reads, not by Electron's own declarations, so a
// test can pass a fake shaped like those members. main.cjs passes the real objects, which is what checks each shape
// against Electron's types.

/** @typedef {{ preventDefault(): void, url?: string }} NavigationEvent */

/**
 * @typedef {{
 *   on(name: string, listener: (event: NavigationEvent, arg?: string | { url?: string }) => void): unknown,
 *   setWindowOpenHandler(handler: () => { action: 'deny' }): void,
 * }} NavigableContents
 */

/**
 * @typedef {{
 *   setPermissionRequestHandler(
 *     handler: (webContents: unknown, permission: string, callback: (granted: boolean) => void) => void,
 *   ): void,
 *   setPermissionCheckHandler(handler: () => boolean): void,
 * }} PermissionSession
 */

/** @typedef {{ url: string, parent?: unknown }} SenderFrame */

/**
 * Who an IPC message came from: the frame that sent it, and the window's own main frame.
 *
 * @typedef {{ senderFrame?: SenderFrame | null, sender?: { mainFrame?: unknown } }} IpcSender
 */

/**
 * What an IPC handler is given. The event is the part of Electron's the guard reads, plus the `returnValue` a
 * synchronous message answers through; a message's arguments come from the page, so they are `any` as Electron
 * declares them, and checking one is the handler's job.
 *
 * @typedef {(event: IpcSender, ...args: any[]) => unknown} IpcHandler
 */

/** @typedef {(event: IpcSender & { returnValue?: unknown }, ...args: any[]) => void} IpcListener */

/** @typedef {{ handle(channel: string, handler: IpcHandler): void, on(channel: string, listener: IpcListener): unknown }} IpcRegistry */

/**
 * The window's web preferences, every isolation setting written out. Electron's defaults are the same today; written
 * here, neither an edit elsewhere nor a change of default can weaken them without a test failing.
 *
 * @param {string} preload The preload script's path.
 */
function webPreferences(preload) {
  return {
    preload,
    contextIsolation: true,
    nodeIntegration: false,
    sandbox: true,
    webSecurity: true,
    webviewTag: false,
  }
}

/**
 * Whether `url` is the app's own page. Packaged, that is the one `index.html` file, whatever its hash or query; in
 * development, the Vite server's origin, so its own reloads and module requests pass.
 *
 * @param {string} url
 * @param {string} appUrl
 * @returns {boolean}
 */
function isAppUrl(url, appUrl) {
  let target
  let app
  try {
    target = new URL(url)
    app = new URL(appUrl)
  } catch {
    // Not a URL at all, so certainly not the app's.
    return false
  }
  if (app.protocol === 'file:') {
    if (target.protocol !== 'file:') return false
    const same = (/** @type {string} */ a, /** @type {string} */ b) =>
      process.platform === 'win32' ? a.toLowerCase() === b.toLowerCase() : a === b
    return same(path.normalize(fileURLToPath(target)), path.normalize(fileURLToPath(app)))
  }
  return target.origin === app.origin
}

/**
 * The URL a navigation event is about, from either of the shapes Electron has passed it in.
 *
 * @param {NavigationEvent} event
 * @param {string | { url?: string }} [arg]
 * @returns {string}
 */
function targetOf(event, arg) {
  if (typeof arg === 'string') return arg
  return arg?.url ?? event?.url ?? ''
}

/**
 * Keep the window on the app: refuse every navigation, redirect and frame navigation that would leave it — which is
 * also what stops a dropped file from loading — open no new window, and attach no webview.
 *
 * @param {NavigableContents} webContents
 * @param {string} appUrl
 */
function lockNavigation(webContents, appUrl) {
  /** @type {(event: NavigationEvent, arg?: string | { url?: string }) => void} */
  const refuseForeign = (event, arg) => {
    if (!isAppUrl(targetOf(event, arg), appUrl)) event.preventDefault()
  }
  webContents.on('will-navigate', refuseForeign)
  webContents.on('will-redirect', refuseForeign)
  webContents.on('will-frame-navigate', refuseForeign)
  webContents.setWindowOpenHandler(() => ({ action: 'deny' }))
  webContents.on('will-attach-webview', (event) => event.preventDefault())
}

/**
 * Refuse every permission a page could ask for. The renderer uses no camera, clipboard, notification or location.
 *
 * @param {PermissionSession} session
 */
function denyPermissions(session) {
  session.setPermissionRequestHandler((_webContents, _permission, callback) => callback(false))
  session.setPermissionCheckHandler(() => false)
}

/**
 * Whether an IPC message came from the window's top frame, showing the app's own page.
 *
 * @param {IpcSender} event
 * @param {string} appUrl
 * @returns {boolean}
 */
function isFromApp(event, appUrl) {
  const frame = event?.senderFrame
  if (!frame) return false
  const top = frame === event.sender?.mainFrame || frame.parent === null
  return top && isAppUrl(frame.url, appUrl)
}

/**
 * `ipcMain`'s two registration methods, each checking the sender first. A request from anywhere but the app's top
 * frame is refused before the handler runs: an invoke rejects, and a synchronous message answers `null`.
 *
 * Every handler in main.cjs goes through this, so a new one is checked before it is written — the same reasoning
 * the API's token middleware rests on: forgetting to check is a hole that looks like working code.
 *
 * @param {IpcRegistry} registry
 * @param {() => string} appUrl Read on every message, so it is the page the window shows now.
 */
function guardIpc(registry, appUrl) {
  // `registry` is `ipcMain`. Named otherwise so the lint rule refusing direct `ipcMain` registration — which is what
  // sends every handler through here — has nothing to say about the one place that registers on it.
  return {
    /**
     * @param {string} channel
     * @param {IpcHandler} handler
     */
    handle(channel, handler) {
      registry.handle(channel, (event, ...args) => {
        if (!isFromApp(event, appUrl())) throw new Error(`Refused ${channel}: not from the app.`)
        return handler(event, ...args)
      })
    },
    /**
     * @param {string} channel
     * @param {IpcListener} listener
     */
    on(channel, listener) {
      registry.on(channel, (event, ...args) => {
        if (!isFromApp(event, appUrl())) {
          event.returnValue = null
          return
        }
        listener(event, ...args)
      })
    },
  }
}

/**
 * Open a folder in the file manager — and only a folder. `shell.openPath` on a file opens it with its default
 * handler, which for a program means running it; the one caller opens the library folder. Resolves like
 * `shell.openPath` does: '' when it worked, otherwise a sentence saying why not.
 *
 * @param {{ openPath(path: string): Promise<string> }} shell
 * @param {{ statSync(path: string): { isDirectory(): boolean } }} fs
 * @param {string} target
 * @returns {Promise<string>}
 */
async function openDirectory(shell, fs, target) {
  if (!target) return ''
  let stat
  try {
    stat = fs.statSync(target)
  } catch {
    return `${target} does not exist.`
  }
  if (!stat.isDirectory()) return `${target} is not a folder, so it was not opened.`
  return shell.openPath(target)
}

module.exports = {
  webPreferences,
  lockNavigation,
  denyPermissions,
  guardIpc,
  openDirectory,
}
