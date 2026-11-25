import { useEffect, useRef, type RefObject } from 'react'

/**
 * A ref that puts the cursor in its element as soon as that element appears.
 *
 * For inline editors that are revealed *by* a user action — the tab rename box, the library save-as box. React's
 * `autoFocus` does exactly this (it calls `focus()` on mount, it is not the HTML attribute), but `autoFocus` is
 * a document-load concept, and stealing focus on load is what jsx-a11y's `no-autofocus` rule exists to stop.
 * Focusing a control the user just asked for is the opposite: leaving focus behind means they have to hunt for
 * the box they opened. Saying it this way keeps the rule enforced everywhere rather than exempting these files.
 */
export function useFocusOnMount<T extends HTMLElement>(): RefObject<T | null> {
  const ref = useRef<T>(null)

  useEffect(() => {
    ref.current?.focus()
  }, [])

  return ref
}
