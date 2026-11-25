import type { ApiState } from './workspace/apiState.js'

// The preload bridge exposed by Electron (app/electron/preload.cjs). Present only inside Electron — hence
// optional on Window; a plain browser has no `window.synapticLens`.
//
// Exported because preload.cjs declares the object it exposes `@satisfies` this, so `npm run typecheck` holds the
// implementation to it; preloadBridge.test.ts holds the keys of what is actually exposed to it at runtime.
export interface SynapticLensBridge {
  getBackendPort: () => Promise<number | null>
  getApiToken: () => Promise<string | null>
  /** The backend's state as of now; `onApiState` follows it from there. */
  getApiState: () => Promise<ApiState>
  /** Follow the backend's state. Returns the function that stops following. */
  onApiState: (callback: (state: ApiState) => void) => () => void
  /** Restart the whole app — the recovery for a backend that is gone. */
  relaunch: () => Promise<void>
  /**
   * Follow writes to disk that failed after their save had already resolved — the main process writes on a timer.
   * Returns the function that stops following.
   */
  onPersistFailed: (
    callback: (failure: { what: 'settings' | 'session'; reason: string }) => void,
  ) => () => void
  /**
   * Files that could not be read at launch and were kept under another name, so the app started from defaults.
   * Pulled on mount rather than pushed: the main process reads them before any window exists.
   */
  getReadFailures: () => Promise<{ what: 'settings' | 'session'; keptAs: string; reason: string }[]>
  getSettingsSync: () => unknown
  saveSettings: (partial: unknown) => Promise<unknown>
  getSession: () => Promise<unknown>
  saveSession: (layout: unknown) => Promise<unknown>
  clearSession: () => Promise<unknown>
  pickDirectory: (defaultPath?: string) => Promise<string | null>
  /** Native Save dialog for a file the caller will write, e.g. a receiver's capture. Null if cancelled. */
  pickSaveFile: (defaultPath?: string) => Promise<string | null>
  /** Native Open dialog for a file to import as a source, from anywhere on disk. Null if cancelled. */
  pickOpenFile: () => Promise<string | null>
  saveThemeFile: (suggestedName: string, contents: string) => Promise<{ saved: boolean }>
  openThemeFile: () => Promise<{ fileName: string; text: string } | null>
  openPath: (path: string) => Promise<string>
  showItem: (path: string) => Promise<void>
}

declare global {
  interface Window {
    synapticLens?: SynapticLensBridge
  }
}
