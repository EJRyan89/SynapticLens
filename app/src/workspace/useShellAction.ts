import { useCallback } from 'react'
import { useFailureText } from '../shared/failureText.js'
import { raiseNotice, reasonOf, type NoticeKind } from '../shared/appNotices.js'

/**
 * Fire one of the shell's own operations — opening, renaming or closing a tab — and say so on screen if it fails.
 *
 * The shell has no panel with an error line, so a failure becomes a notice: what failed as its title, and the
 * reason in the same words a panel would use (`useFailureText`), falling back to what was thrown. Returns nothing,
 * which is what lets it stand in for the void-returning handlers `TabBar` and `Landing` declare instead of handing
 * React a promise it would discard.
 */
export function useShellAction() {
  const failureText = useFailureText()
  return useCallback(
    (kind: NoticeKind, op: Promise<unknown>): void => {
      void op.catch((error: unknown) => raiseNotice(kind, failureText(error, reasonOf(error))))
    },
    [failureText],
  )
}
