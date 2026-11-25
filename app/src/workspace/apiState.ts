/**
 * Where the backend process is, as the Electron main process reports it (`app/electron/apiLifecycle.cjs`).
 *
 * The one declaration of the shape for both halves: apiLifecycle.cjs types the states it enters with this through
 * its JSDoc, and `npm run typecheck` checks that file, so a state the main process could send and this does not
 * describe fails the build.
 */
export type ApiState =
  | { status: 'starting' }
  | { status: 'running'; port: number }
  /** No port was announced in time. */
  | { status: 'failed'; cause: 'timeout' }
  /** The process could not be started at all; `detail` is the operating system's reason. */
  | { status: 'failed'; cause: 'spawn'; detail: string }
  /** It exited before announcing its port. */
  | { status: 'failed'; cause: 'exit'; code: number | null; signal: string | null }
  /** It exited after starting, and nobody asked it to. */
  | { status: 'exited'; code: number | null; signal: string | null }

/** Whether the backend is gone for good — failed to start, or exited — so nothing but a restart will help. */
export const isBackendGone = (state: ApiState | null): boolean =>
  state?.status === 'failed' || state?.status === 'exited'
