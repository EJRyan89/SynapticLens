/**
 * Turn a thrown value into something worth showing a user.
 *
 * **The last resort, not the first.** `useFailureText` asks this only once it has no sentence of its own for
 * the failure's `kind` — so what follows is what to show when the server's English is the best there is: a kind
 * this app has no prose for, a failure carrying no kind at all, or no response to read.
 *
 * What the server wrote for a person wins, then the caller's translated `fallback`. In order:
 *
 * - **A non-blank string body** is shown as written.
 * - **An RFC 9457 problem body** (`application/problem+json`) shows its `detail`, which is where the API puts the
 *   sentence for a refusal. Its `title` is never shown: it is the status phrase in English ("Conflict"), which
 *   says nothing the fallback does not.
 * - **Any other response** — an empty body, a problem with no `detail` (an unexpected 500, a framework 400) —
 *   gets the fallback. A body is never rendered as JSON: braces and keys are not a message.
 * - **No response at all** (a network failure, a timeout) shows the error's own message, the only specific thing
 *   there is. When a response *did* arrive, that message is axios's "Request failed with status code …", so the
 *   fallback is preferred to it.
 *
 * Blank means empty after trimming, and it matters: axios hands over `""` for a bodiless response, which is a
 * string rather than nothing.
 */
export function toMessage(error: unknown, fallback: string): string {
  const err = error as { response?: { data?: unknown }; message?: unknown } | null | undefined

  if (err?.response) {
    const data = err.response.data
    if (isWritten(data)) return data
    if (typeof data === 'object' && data !== null) {
      const detail = (data as { detail?: unknown }).detail
      if (isWritten(detail)) return detail
    }
    return fallback
  }

  return isWritten(err?.message) ? err.message : fallback
}

/** A string with something in it. */
function isWritten(value: unknown): value is string {
  return typeof value === 'string' && value.trim() !== ''
}
