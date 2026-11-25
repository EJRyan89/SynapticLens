import type { KeyboardEvent } from 'react'

export type TabListOrientation = 'horizontal' | 'vertical'

/** Props to spread onto each element carrying `role="tab"`. */
export interface TabProps {
  tabIndex: number
  onKeyDown: (event: KeyboardEvent<HTMLElement>) => void
  'data-tab-id': string
}

/**
 * Keyboard behaviour for a tab strip, per the WAI-ARIA tabs pattern.
 *
 * Written once and used by all three strips in the app — the workspace tabs and the settings dialog's module
 * list and section tabs — so they cannot drift into behaving differently.
 *
 * **Roving tabIndex**: the active tab is `0` and the rest are `-1`, so the whole strip is a *single* Tab stop
 * and arrows move within it. Tabbing through every tab in turn is what the naive fix produces, and it gets
 * worse with every tab the user opens.
 *
 * **Automatic activation** — moving also selects. The APG recommends this when the panels are already there,
 * which they are: `WorkspaceHost` keeps every workspace mounted so switching costs nothing.
 *
 * The handler belongs on each tab and **not** on the `role="tablist"` container: `tablist` is a non-interactive
 * role, so a handler there trips `jsx-a11y/interactive-supports-focus` — and it would be wrong anyway, since the
 * key must act on the tab that has focus rather than on whichever one is selected.
 *
 * **Apply these to a `role="tab"` element as literal attributes, not `{...tabProps}`.** jsx-a11y analyses the
 * source statically, so a spread hides `tabIndex`/`onKeyDown` from it and a correctly-fixed tab still reports
 * `interactive-supports-focus`. Buttons happen not to trip it (they are focusable already), but writing all
 * three call sites the same way keeps the next `<div role="tab">` from inheriting a silent failure.
 */
export function useTabListNavigation({
  ids,
  activeId,
  onActivate,
  onClose,
  orientation = 'horizontal',
}: {
  ids: readonly string[]
  activeId: string | null
  onActivate: (id: string) => void
  /** Omit for a strip whose tabs cannot be closed; Delete is then left alone for whatever is focused. */
  onClose?: (id: string) => void
  orientation?: TabListOrientation
}): { tabProps: (id: string) => TabProps } {
  const [previousKey, nextKey] =
    orientation === 'vertical' ? ['ArrowUp', 'ArrowDown'] : ['ArrowLeft', 'ArrowRight']

  // Focus has to follow the selection, or the next key press still originates from the old element. The lookup
  // goes through the enclosing tablist by id rather than by index, so it stays correct even if the rendered
  // order ever stops matching `ids`.
  const focusTab = (from: HTMLElement, id: string): void => {
    const list = from.closest('[role="tablist"]')
    const next = list?.querySelector<HTMLElement>(`[data-tab-id="${CSS.escape(id)}"]`)
    next?.focus()
  }

  const goTo = (event: KeyboardEvent<HTMLElement>, index: number): void => {
    const id = ids[(index + ids.length) % ids.length]
    if (id === undefined) {
      return
    }
    event.preventDefault()
    onActivate(id)
    focusTab(event.currentTarget, id)
  }

  const onKeyDown = (event: KeyboardEvent<HTMLElement>): void => {
    // The key acts on the tab it came from, which under a roving tabIndex is the one with focus. Anything
    // bubbling up from a control nested inside a tab (the rename box) is not this tab's business.
    if (event.currentTarget !== event.target) {
      return
    }

    const id = event.currentTarget.dataset.tabId
    const index = id === undefined ? -1 : ids.indexOf(id)
    if (index < 0) {
      return
    }

    switch (event.key) {
      case previousKey:
        goTo(event, index - 1)
        break
      case nextKey:
        goTo(event, index + 1)
        break
      case 'Home':
        goTo(event, 0)
        break
      case 'End':
        goTo(event, ids.length - 1)
        break
      case 'Enter':
      case ' ':
        event.preventDefault()
        onActivate(ids[index])
        break
      case 'Delete':
        // Only when the strip actually closes things. Swallowing Delete on a strip that does not would break
        // typing in anything nested inside a tab.
        if (onClose) {
          event.preventDefault()
          onClose(ids[index])
        }
        break
      default:
        break
    }
  }

  return {
    tabProps: (id: string) => ({
      tabIndex: id === activeId ? 0 : -1,
      onKeyDown,
      'data-tab-id': id,
    }),
  }
}
