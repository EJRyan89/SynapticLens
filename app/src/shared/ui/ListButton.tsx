import type { ButtonHTMLAttributes } from 'react'

type ListButtonVariant = 'chip' | 'row'

// Whole class names in a lookup, never interpolated — Tailwind's scanner reads source text, so a computed
// class produces no CSS and the style silently vanishes. Same discipline as Button's VARIANTS/SIZES.
const VARIANTS: Record<ListButtonVariant, string> = {
  chip: 'px-1.5 py-0.5 font-mono',
  row: 'w-full px-2 py-1 text-left',
}

// A token, not an alpha blend, so `themeContrast.test.ts` can see it — the gate reads `--name: #hex`
// declarations, and `bg-accent/15` was a background nothing measured. It left a DevicePanel row's muted count
// at 4.36:1 in light and its "non-conforming" badge at 4.11:1 in dark. `--surface-selected` fits unchanged:
// these rows sit on `--bg`, the same surface the feed rows do.
const SELECTED = 'border-accent bg-surface-selected'

// Per-variant because the two differ by more than layout: a chip's label is muted until it is the chosen one,
// while a row's stays at content colour throughout. Collapsing them would have been a quiet restyle of the
// index strip, which is the kind of change a refactor is not supposed to make.
const UNSELECTED: Record<ListButtonVariant, string> = {
  chip: 'border-edge text-muted hover:bg-surface2',
  row: 'border-edge hover:bg-surface2',
}

interface ListButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: ListButtonVariant
  /**
   * Marks the button as the chosen one of a set, and is what drives `aria-pressed`.
   *
   * **Omitting it is meaningful**: the button is then a plain action and carries no `aria-pressed` at all.
   * Defaulting to `false` would announce every action as a toggle that happens to be off.
   */
  selected?: boolean
}

/**
 * A bordered button that appears in a list or a strip — selectable rows and index chips.
 *
 * Exists because the same markup was written four times outside `shared/ui/` (the index chip in
 * `MessageSetResult`, the device row in `DevicePanel`, the outlier row in `TimingPanel`) — the fan-out
 * `CLAUDE.md`'s "keep the control vocabulary small" rule exists to stop. `Button` is not the home for it: its
 * variants are all filled backgrounds and it has no notion of one item being the selected one.
 */
export function ListButton({
  variant = 'row',
  selected,
  className = '',
  ...rest
}: ListButtonProps) {
  return (
    <button
      type="button"
      aria-pressed={selected}
      className={`rounded border text-xs ${VARIANTS[variant]} ${
        selected ? SELECTED : UNSELECTED[variant]
      } ${className}`}
      {...rest}
    />
  )
}
