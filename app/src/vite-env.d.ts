/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Backend port for the browser/dev fallback when not running inside Electron. */
  readonly VITE_API_PORT?: string

  /**
   * API token for the same fallback. The API mints one per launch and prints it beside the port, so both are
   * copied into `app/.env.local` after each restart; inside Electron the preload bridge supplies it instead.
   */
  readonly VITE_API_TOKEN?: string
}
