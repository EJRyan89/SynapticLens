/**
 * How a failed request says the backend was not there to answer.
 *
 * Its own module rather than part of `http.ts` because `useFailureText` reads it on every failure, and suites mock
 * `http.ts` wholesale to stub `Api` — so living there would make every one of them supply this too, or render a
 * failure as a crash in the hook that reports it.
 */

/**
 * A request refused before it was sent, because Electron reports no backend: the API never started.
 *
 * Its own type so `useFailureText` can say so in the reader's language. The message is for the console; nothing
 * shows it to a user.
 */
export class BackendUnavailableError extends Error {
  constructor() {
    super('The SynapticLens API is not running, so the request was not sent.')
    this.name = 'BackendUnavailableError'
  }
}

/**
 * Whether a failed request means the backend was not there to answer: refused before sending because none started,
 * or sent and never answered. A response that did arrive, however bare, is the backend answering.
 */
export function isBackendUnreachable(error: unknown): boolean {
  if (error instanceof BackendUnavailableError) return true
  const err = error as { isAxiosError?: unknown; response?: unknown; code?: unknown } | null
  return err?.isAxiosError === true && err.response === undefined && err.code === 'ERR_NETWORK'
}
