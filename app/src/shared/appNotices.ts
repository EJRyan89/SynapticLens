/**
 * Failures with no panel of their own to report them, held for the shell to show.
 *
 * Two kinds, deliberately few: an action the shell itself took (opening, renaming or closing a tab) and something
 * of the user's that was not kept or not read (settings, the tab session saved, read or restored, a theme file). Everything else that has no home stays with
 * `reportError`, on the console — the line drawn is "would the user otherwise lose something, or wonder why nothing
 * happened". A failure that already has a home is not one: reading a theme file that fails is said in the import's
 * own rejected list. A new kind is a member of `NoticeKind` and a sentence under `common.notices`, or the catalogue
 * check fails.
 *
 * A module-level store rather than React state because the raisers are not all components: the settings provider
 * and the session hook save from callbacks, and threading a setter to each would be the same store spelled worse.
 */

export type NoticeKind =
  | 'openTabFailed'
  | 'renameTabFailed'
  | 'closeTabFailed'
  | 'settingsNotSaved'
  | 'settingsNotRead'
  | 'sessionNotSaved'
  | 'sessionNotRead'
  | 'sessionNotRestored'
  | 'themeNotSaved'

export interface Notice {
  readonly id: number
  readonly kind: NoticeKind
  /** The reason, already in words — a failure sentence, or the operating system's own message. */
  readonly detail: string
}

let notices: readonly Notice[] = []
let nextId = 1
const listeners = new Set<() => void>()

function publish(next: readonly Notice[]) {
  notices = next
  for (const listener of listeners) listener()
}

/**
 * Say that something failed. One notice per kind: raising a kind already shown replaces its reason rather than
 * adding a line, since a save retried on every change would otherwise stack one per keystroke.
 */
export function raiseNotice(kind: NoticeKind, detail: string): void {
  const existing = notices.find((n) => n.kind === kind)
  publish(
    existing
      ? notices.map((n) => (n === existing ? { ...n, detail } : n))
      : [...notices, { id: nextId++, kind, detail }],
  )
}

/** Put a notice away. */
export function dismissNotice(id: number): void {
  publish(notices.filter((n) => n.id !== id))
}

/** The notices now, oldest first. Pairs with `subscribeNotices` for `useSyncExternalStore`. */
export const getNotices = (): readonly Notice[] => notices

/** Be told of every change. Returns the unsubscribe. */
export function subscribeNotices(listener: () => void): () => void {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

/** The reason a thrown value carries, for a failure that has no response to read a sentence from. */
export function reasonOf(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}
