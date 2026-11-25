import { useCallback } from 'react'
import { useFailureText } from './failureText.js'

/**
 * Run a workspace control action, refresh the list it affected, and put any failure on the error line.
 *
 * Shared because it is not direction-specific, which `CLAUDE.md`'s parity rule makes the deciding test: the
 * Simulator and Receiver workspaces need the same thing for the same reason. A control written as
 * `Api.x(id).then(refresh)` with no `catch` makes a start that failed (a port already in use, an unreachable API)
 * look exactly like one that worked: no error, and a list that simply does not change.
 *
 * What it is *not* for: a receiver that cannot bind still returns 200, carrying `status: "Error"` and a detail
 * the row already shows. The failure caught here is the request itself failing, not the operation reporting a
 * problem through its own result.
 *
 * `fallback` is passed in rather than translated here because the two callers read `error` from different i18n
 * namespaces.
 */
export function useWorkspaceControl(
  // `unknown`, not `void`: both callers' `refresh` is async, and `.then(refresh)` chains that promise rather than
  // dropping it. Declaring `void` would be a lie the `no-misused-promises` rule correctly rejects.
  refresh: () => unknown,
  setError: (message: string) => void,
  fallback: string,
): (op: () => Promise<unknown>) => void {
  const failureText = useFailureText()

  return useCallback(
    (op: () => Promise<unknown>) => {
      op()
        .then(refresh)
        .catch((e: unknown) => setError(failureText(e, fallback)))
    },
    [refresh, setError, fallback, failureText],
  )
}
