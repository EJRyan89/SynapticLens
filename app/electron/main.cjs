const { app, BrowserWindow, ipcMain, dialog, shell, session: electronSession } = require('electron')
const { spawn } = require('node:child_process')
const path = require('node:path')
const fs = require('node:fs')
const store = require('./settingsStore.cjs')
const { resolveApiLauncher } = require('./apiLauncher.cjs')
const { resolveAppPaths } = require('./appPaths.cjs')
const { resolveAppUrl } = require('./appUrl.cjs')
const { saveThemeFile, openThemeFile } = require('./themeFiles.cjs')
const { reportStartupFailure } = require('./startupFailure.cjs')
const { createApiLifecycle } = require('./apiLifecycle.cjs')
const { debounceSave } = require('./debouncedSave.cjs')
const {
  webPreferences,
  lockNavigation,
  denyPermissions,
  guardIpc,
  openDirectory,
} = require('./windowSecurity.cjs')

// The app's own page: the Vite server in development, the built index.html otherwise — and never a page the
// environment names once packaged. Everything windowSecurity.cjs enforces is measured against it; appUrl.cjs has why.
const appUrl = resolveAppUrl({
  isPackaged: app.isPackaged,
  rendererUrl: process.env.ELECTRON_RENDERER_URL,
  electronDir: __dirname,
})

// Every IPC handler registers through this, so each checks its sender before it runs — windowSecurity.cjs has why.
const ipc = guardIpc(ipcMain, () => appUrl)

/** @type {number | null} */
let backendPort = null
/** @type {string | null} */
let apiToken = null
/** @type {import('electron').BrowserWindow | null} */
let mainWindow = null

// Persistent config location: %LOCALAPPDATA%\SynapticLens on Windows, else Electron's userData.
// Derived by the shared resolver rather than here, because the smoke fixture needs the same answer to isolate
// the app under test — and when the rule was written out in both places, nothing checked they agreed.
// `certificatesDir` is where the backend looks for PEM certificates on a platform whose OS store is not a real
// answer; it is passed to the API by environment and created at startup, both below.
const { configDir, libraryDir, certificatesDir } = resolveAppPaths({
  isWindows: process.platform === 'win32',
  localAppData: process.env.LOCALAPPDATA,
  userData: app.getPath('userData'),
})

// electron-store instances (built in app.whenReady() — it's ESM, loaded via dynamic import) plus in-memory
// copies. The in-memory copies back the synchronous first-paint read; writes are debounced so frequent
// updates (session layout on every tab change, typing a library path) don't thrash the disk.
/** @type {import('./settingsStore.cjs').SettingsStore | null} */
let settingsStore = null
/** @type {import('./settingsStore.cjs').SettingsStore | null} */
let sessionStore = null
// The settings and session objects as the renderer last saved them. Opaque here: the stores' schema is what holds
// their shape, on every write.
/** @type {any} */
let settings = null
/** @type {any} */
let session = null
// The files the stores could not use and kept aside (settingsStore.cjs). The stores open before any window exists,
// so there is nothing to push this to; the window reads it on mount, as it does `api-state`.
/** @type {import('./settingsStore.cjs').SetAside[]} */
let readFailures = []

// A write that fails is said in the window, by what was not saved — debouncedSave.cjs has why it cannot be left to
// the renderer's own save, which resolved long before the disk was touched.
/** @type {(what: 'settings' | 'session') => (error: Error) => void} */
const reportPersistFailure = (what) => (error) => {
  console.error(`[persist] saving ${what} failed:`, error)
  if (mainWindow && !mainWindow.isDestroyed()) {
    mainWindow.webContents.send('persist-failed', { what, reason: error.message })
  }
}
const saveSettingsSoon = debounceSave(
  () => settingsStore,
  () => settings,
  reportPersistFailure('settings'),
)
const saveSessionSoon = debounceSave(
  () => sessionStore,
  () => session,
  reportPersistFailure('session'),
)

// The API from spawn to exit. Every state is pushed to the window, which is how a backend that failed to start,
// or died later, gets said on screen rather than only in this process's log — apiLifecycle.cjs has the states.
const api = createApiLifecycle({
  spawn,
  onState: (state) => {
    if (mainWindow && !mainWindow.isDestroyed()) mainWindow.webContents.send('api-state', state)
  },
})

// Launch the .NET API and resolve once it prints its dynamic port. In dev this prefers the apphost
// (SynapticLens.Api.exe) so the process is uniquely named for a `processName` debugger attach — see
// apiLauncher.cjs.
async function startApi() {
  const { command, args } = resolveApiLauncher({
    isPackaged: app.isPackaged,
    isWindows: process.platform === 'win32',
    resourcesPath: process.resourcesPath,
    repoRoot: path.resolve(__dirname, '..', '..'),
  })

  // The certificate directory rides on the environment rather than an argument, because the API is not the
  // only process that needs it: it spawns the out-of-process worker, which inherits this and so makes the
  // same choice of certificate source. An argument would reach the API alone.
  const started = await api.start(command, args, {
    ...process.env,
    SYNAPTICLENS_CERTIFICATES_PATH: certificatesDir,
  })
  backendPort = started.port
  apiToken = started.token
}

function createWindow() {
  const win = new BrowserWindow({
    width: 1400,
    height: 900,
    // The smallest size the layout is checked at — the tab-bar-overflow smoke flow drives the window to exactly
    // this. Below it nothing is promised, so the window does not go there.
    minWidth: 1024,
    minHeight: 640,
    title: 'SynapticLens',
    backgroundColor: '#1e1f22',
    webPreferences: webPreferences(path.join(__dirname, 'preload.cjs')),
  })
  mainWindow = win
  win.on('closed', () => {
    if (mainWindow === win) mainWindow = null
  })
  // Before the first load, so there is no moment at which the window could be sent somewhere else.
  lockNavigation(win.webContents, appUrl)

  win.loadURL(appUrl)
}

ipc.handle('backend-port', () => backendPort)

// The token every API request must carry. Reaches the renderer only through this channel — a web page has no
// way to ask for it, which is the whole reason it is announced on the API's stdout rather than over HTTP.
ipc.handle('api-token', () => apiToken)

// The API's state as of now. Pushed on every change as well (`api-state` above), but a window that loads after the
// last change would never hear it — this is what the renderer reads on mount.
ipc.handle('api-state', () => api.state)

// The recovery the backend banner offers: a dead API takes every workspace's state with it, so the honest fix is
// a fresh app. `quit`, not `exit`, so `before-quit` still stops the API on the way out.
ipc.handle('app:relaunch', () => {
  app.relaunch()
  app.quit()
})

// Settings: synchronous getter for first-paint hydration; setter stores the full object + persists (debounced).
ipc.on('settings:get-sync', (e) => {
  e.returnValue = settings
})
ipc.handle('settings:set', (_e, next) => {
  settings = next
  saveSettingsSoon.schedule()
  return settings
})

// Session (restorable tab layout): read once on launch, write on change, clear when disabled.
ipc.handle('session:get', () => session)
ipc.handle('session:set', (_e, layout) => {
  session = layout
  saveSessionSoon.schedule()
})
ipc.handle('session:clear', () => {
  sessionStore?.clear()
  session = sessionStore ? sessionStore.store : null
})

// The settings or session file that could not be read at launch and was kept under another name. The window turns
// each into a notice naming where the original is, so a reset to defaults is never the user's only clue.
ipc.handle('persist:read-failures', () => readFailures)

// Native folder picker (e.g. for the message library path). Returns the chosen path or null if cancelled.
ipc.handle('dialog:pick-directory', async (_e, defaultPath) => {
  /** @type {import('electron').OpenDialogOptions} */
  const opts = { properties: ['openDirectory', 'createDirectory'] }
  if (defaultPath) opts.defaultPath = defaultPath
  const res = mainWindow
    ? await dialog.showOpenDialog(mainWindow, opts)
    : await dialog.showOpenDialog(opts)
  return res.canceled || res.filePaths.length === 0 ? null : res.filePaths[0]
})

// Native Save dialog for a file the renderer is about to have written — a receiver's capture. A Save dialog rather
// than an Open one because the file usually does not exist yet. Returns the chosen path or null if cancelled; the
// path goes back to the renderer, which hands it to the API, so no file is touched here.
ipc.handle('dialog:pick-save-file', async (_e, defaultPath) => {
  /** @type {import('electron').SaveDialogOptions} */
  const opts = {}
  if (defaultPath) opts.defaultPath = defaultPath
  const res = mainWindow
    ? await dialog.showSaveDialog(mainWindow, opts)
    : await dialog.showSaveDialog(opts)
  return res.canceled || !res.filePath ? null : res.filePath
})

// Native Open dialog for a file to import as a source, from anywhere on disk. Returns the chosen path or null if
// cancelled; the renderer hands the path to the import endpoint, which reads it, so no file is opened here. The
// HL7 filter mirrors `MessageLibrary.Extensions` and is a convenience only — the second filter lets any file be
// chosen, because the import takes any path and an export can be named anything.
ipc.handle('dialog:pick-open-file', async () => {
  /** @type {import('electron').OpenDialogOptions} */
  const opts = {
    properties: ['openFile'],
    filters: [
      { name: 'HL7', extensions: ['hl7', 'txt', 'msg'] },
      { name: '*', extensions: ['*'] },
    ],
  }
  const res = mainWindow
    ? await dialog.showOpenDialog(mainWindow, opts)
    : await dialog.showOpenDialog(opts)
  return res.canceled || res.filePaths.length === 0 ? null : res.filePaths[0]
})

// Theme export/import through native Save and Open dialogs. The renderer sends contents and a suggested name,
// never a path — themeFiles.cjs has the bounds, and parsing the file stays in the renderer.
ipc.handle('theme:save', (_e, suggestedName, contents) =>
  saveThemeFile({
    dialog,
    fs,
    window: mainWindow,
    defaultDir: app.getPath('documents'),
    suggestedName,
    contents,
  }),
)
ipc.handle('theme:open', () => openThemeFile({ dialog, fs, window: mainWindow }))

// Reveal in the OS file manager: open a folder, or highlight a specific file. Opening is folders only, because
// `shell.openPath` on a file opens it with its default handler, and for a program that means running it.
ipc.handle('shell:open-path', (_e, p) => openDirectory(shell, fs, p))
ipc.handle('shell:show-item', (_e, p) => {
  if (p) shell.showItemInFolder(p)
})

app
  .whenReady()
  .then(async () => {
    // electron-store is ESM — construct the stores first, then seed the in-memory copies used for the
    // synchronous first-paint read, before any window (and thus any renderer request) exists.
    const stores = await store.createStores({
      cwd: configDir,
      libraryPath: libraryDir,
    })
    settingsStore = stores.settings
    sessionStore = stores.session
    settings = settingsStore.store
    session = sessionStore.store
    readFailures = stores.setAside

    // Make sure the configured message library folder exists so the tool can populate it. Best effort: a folder
    // that cannot be made is named by the library panel when it lists it (LibraryDirNotFound), so this only logs.
    try {
      fs.mkdirSync(settings.hl7.simulator.libraryPath, { recursive: true })
    } catch (error) {
      console.warn('[startup] could not create the message library folder:', error)
    }

    // Same treatment for the certificate directory, which the backend reads where the OS has no store worth
    // reading. Created rather than merely named so the picker's "put a PEM file here" is somewhere that exists.
    // Not a setting: the source is constructed once when the API starts, so moving it would need a restart to
    // take effect, and what makes an empty picker usable is being told the path rather than being able to change
    // it.
    try {
      fs.mkdirSync(certificatesDir, { recursive: true })
    } catch (error) {
      // Best effort: the picker still names the folder, and lists nothing until it exists.
      console.warn('[startup] could not create the certificate folder:', error)
    }

    // A failed start still opens the window: the lifecycle holds the failure as a state, and the window's banner
    // is where it is said. A native error box here would say it once and leave a window that cannot explain
    // itself.
    try {
      await startApi()
    } catch (e) {
      console.error('Failed to start API:', e)
    }
    // The renderer asks for no permission at all, so none is granted to any page that does.
    denyPermissions(electronSession.defaultSession)
    createWindow()
    app.on('activate', () => {
      if (BrowserWindow.getAllWindows().length === 0) createWindow()
    })
  })
  .catch((error) => {
    // Anything thrown above leaves no window, so it is reported rather than left as a silent, windowless process —
    // startupFailure.cjs has why. `app.exit` skips `before-quit`, so the API is stopped here if it had started.
    api.stop()
    reportStartupFailure({ dialog, app, log: console.error, error, configDir })
  })

// The one `process.platform` branch left inline on purpose: Electron's standard idiom for keeping a macOS app
// alive with no windows open. It carries no behaviour of ours to get wrong, so the platform-branch sweep in
// docs/guidelines/code-review.md does not apply, and a parameterised seam like apiLauncher.cjs's `isWindows`
// would cost more than the risk it covers.
app.on('window-all-closed', () => {
  if (process.platform !== 'darwin') app.quit()
})
// A change still inside its debounce window was already acknowledged to the renderer, so it is written before the
// process goes — debouncedSave.cjs has why. The API is stopped through the lifecycle, so the exit this causes is
// not reported to a window that is closing anyway.
app.on('before-quit', () => {
  saveSettingsSoon.flush()
  saveSessionSoon.flush()
  api.stop()
})
