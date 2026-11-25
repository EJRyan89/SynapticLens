const { contextBridge, ipcRenderer } = require('electron')

/** @typedef {import('../src/global.js').SynapticLensBridge} SynapticLensBridge */
/** @typedef {import('electron').IpcRendererEvent} IpcRendererEvent */

// Minimal, safe surface for the renderer. `@satisfies` holds it to the renderer's declaration of the bridge: a
// member missing, extra, or of another shape fails `npm run typecheck`.
contextBridge.exposeInMainWorld(
  'synapticLens',
  /** @satisfies {SynapticLensBridge} */ ({
    // Discover the backend port the main process launched.
    getBackendPort: () => ipcRenderer.invoke('backend-port'),

    // The token every API request must present. The main process read it from the API's standard output; nothing
    // outside this process tree can obtain it.
    getApiToken: () => ipcRenderer.invoke('api-token'),

    // Whether the API is starting, running, failed to start, or exited — read on mount, then followed. The callback
    // receives each new state; the returned function stops following.
    getApiState: () => ipcRenderer.invoke('api-state'),
    onApiState: (callback) => {
      /** @type {(event: IpcRendererEvent, state: Parameters<typeof callback>[0]) => void} */
      const listener = (_e, state) => callback(state)
      ipcRenderer.on('api-state', listener)
      return () => ipcRenderer.removeListener('api-state', listener)
    },
    // Restart the whole app: the recovery for a backend that is gone.
    relaunch: () => ipcRenderer.invoke('app:relaunch'),

    // A settings or session write that failed on disk, after the save itself had resolved. The callback receives
    // { what: 'settings' | 'session', reason }; the returned function stops following.
    onPersistFailed: (callback) => {
      /** @type {(event: IpcRendererEvent, failure: Parameters<typeof callback>[0]) => void} */
      const listener = (_e, failure) => callback(failure)
      ipcRenderer.on('persist-failed', listener)
      return () => ipcRenderer.removeListener('persist-failed', listener)
    },

    // The settings or session file that could not be read at launch and was kept under another name, as
    // [{ what: 'settings' | 'session', keptAs, reason }]. Read on mount: the stores open before any window exists.
    getReadFailures: () => ipcRenderer.invoke('persist:read-failures'),

    // Settings: synchronous read for first-paint hydration (no theme flash); async persist.
    getSettingsSync: () => ipcRenderer.sendSync('settings:get-sync'),
    saveSettings: (partial) => ipcRenderer.invoke('settings:set', partial),

    // Session (restorable tab layout).
    getSession: () => ipcRenderer.invoke('session:get'),
    saveSession: (layout) => ipcRenderer.invoke('session:set', layout),
    clearSession: () => ipcRenderer.invoke('session:clear'),

    // Native folder picker; resolves to the chosen path or null if cancelled.
    pickDirectory: (defaultPath) => ipcRenderer.invoke('dialog:pick-directory', defaultPath),
    // Native Save dialog for a file something is about to write (a receiver's capture); the chosen path or null.
    pickSaveFile: (defaultPath) => ipcRenderer.invoke('dialog:pick-save-file', defaultPath),
    // Native Open dialog for a file to import as a source; the chosen path or null.
    pickOpenFile: () => ipcRenderer.invoke('dialog:pick-open-file'),

    // Theme files through native Save/Open dialogs. Save resolves to { saved }; open to { fileName, text } or null.
    saveThemeFile: (suggestedName, contents) =>
      ipcRenderer.invoke('theme:save', suggestedName, contents),
    openThemeFile: () => ipcRenderer.invoke('theme:open'),

    // Reveal in the OS file manager.
    openPath: (path) => ipcRenderer.invoke('shell:open-path', path),
    showItem: (path) => ipcRenderer.invoke('shell:show-item', path),
  }),
)
