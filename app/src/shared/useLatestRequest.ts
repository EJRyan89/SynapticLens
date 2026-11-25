import { useEffect, useMemo, useRef } from 'react'

/** What a request came back with, or that a later one took its place and its answer is nobody's to show. */
type Answer<T> = { current: true; value: T } | { current: false }

/** One request's claim on the view: settles what it is given into an {@link Answer}, and says whether it still holds. */
export interface Turn {
  <T>(request: Promise<T>): Promise<Answer<T>>
  current: () => boolean
}

export interface LatestRequest {
  /** Starts a request, superseding every earlier one. */
  begin: () => Turn
  /** Supersedes every request in flight without starting one — for a selection the user changed by hand. */
  supersede: () => void
}

/**
 * The command-side counterpart of an effect's `live` flag: only the latest request's answer reaches the view.
 *
 * An effect gets its guard for free, because its cleanup runs when its inputs change. A command started by a click
 * has no cleanup, so one that resolves after the user picked something else would otherwise put the previous
 * selection's answer under the new one — with nothing on screen to say it is stale. Each `begin` takes a token,
 * and the answer is compared against the latest token when it arrives rather than when it was asked for.
 *
 * **A superseded failure is swallowed as well as a superseded answer.** The error line describes the request the
 * user is looking at, and an earlier one failing is no more about this selection than its verdict would be. A
 * current failure still rejects, so `useWorkspaceControl` reports it as before.
 *
 * Unmounting supersedes too, so a request outliving its tab cannot reach a parent's `onSelect`.
 */
export function useLatestRequest(): LatestRequest {
  const latest = useRef(0)
  useEffect(
    () => () => {
      latest.current++
    },
    [],
  )
  return useMemo(
    () => ({
      begin: () => {
        const token = ++latest.current
        const current = () => token === latest.current
        const settle = async <T>(request: Promise<T>): Promise<Answer<T>> => {
          let value: T
          try {
            value = await request
          } catch (e) {
            if (current()) throw e
            return { current: false }
          }
          return current() ? { current: true, value } : { current: false }
        }
        return Object.assign(settle, { current })
      },
      supersede: () => {
        latest.current++
      },
    }),
    [],
  )
}
