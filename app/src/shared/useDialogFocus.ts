import { useEffect, useRef, type RefObject } from 'react'

/** What Tab can land on: enabled form controls, links, and anything given a non-negative tabIndex. */
const TAB_STOPS =
  'a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), ' +
  'textarea:not([disabled]), [tabindex]:not([tabindex="-1"])'

/**
 * Focus management for a modal dialog: in when it opens, held inside while it is open, back to the opener when it
 * closes.
 *
 * `aria-modal="true"` tells a screen reader the page behind is inert; it does nothing to the keyboard. Without the
 * hold, Tab walks off the last control onto the page behind the scrim — controls a screen-reader user has just been
 * told are not there, and that a sighted user cannot see. Without the return, closing drops focus to the start of
 * the page, so a keyboard user has to find their way back to where they were.
 *
 * Returns the ref to put on the dialog element, which also needs `tabIndex={-1}` so it can take focus itself on
 * open — the first stop is then the dialog's name, read before any control, rather than whichever control happens
 * to come first.
 *
 * Tab stops are found when the key is pressed, not when the dialog opens, because a dialog with tabs swaps its
 * contents while open.
 */
export function useDialogFocus<T extends HTMLElement>(open: boolean): RefObject<T | null> {
  const ref = useRef<T>(null)

  useEffect(() => {
    if (!open) return
    const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null
    ref.current?.focus()

    const onKeyDown = (event: KeyboardEvent): void => {
      const dialog = ref.current
      if (event.key !== 'Tab' || !dialog) return
      const stops = Array.from(dialog.querySelectorAll<HTMLElement>(TAB_STOPS)).filter(
        (el) => !el.closest('[hidden]'),
      )
      const active = document.activeElement
      const outside = !dialog.contains(active) || active === dialog
      const first = stops[0]
      const last = stops[stops.length - 1]
      if (!first) {
        event.preventDefault()
        dialog.focus()
      } else if (event.shiftKey && (outside || active === first)) {
        event.preventDefault()
        last.focus()
      } else if (!event.shiftKey && (outside || active === last)) {
        event.preventDefault()
        first.focus()
      }
    }

    document.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('keydown', onKeyDown)
      // Only if the opener is still on the page: a dialog opened from a control that has since gone has nowhere
      // meaningful to return to, and focusing a detached element does nothing anyway.
      if (opener?.isConnected) opener.focus()
    }
  }, [open])

  return ref
}
