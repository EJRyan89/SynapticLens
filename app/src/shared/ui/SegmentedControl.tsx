import type { ReactNode } from 'react'

export interface SegmentedOption<T extends string> {
  value: T
  label: ReactNode
  /** Per-option tooltip, for a note qualifying only this choice. */
  title?: string
  testId?: string
}

// Tailwind's scanner reads source text, so an interpolated `grid-cols-${n}` never generates. Whole class
// names in a lookup, same pattern as Landing.tsx's GRID_COLS.
const GRID_COLS: Record<number, string> = {
  1: 'grid-cols-1',
  2: 'grid-cols-2',
  3: 'grid-cols-3',
  4: 'grid-cols-4',
}

/**
 * How the row is laid out. `spaced` is the settings form's look — separate bordered buttons on a grid.
 * `joined` is one border around compact segments, for an inline toolbar where a row of full-size buttons would
 * dominate the bar it sits in. Behaviour and ARIA are identical; only the presentation differs.
 */
export type SegmentedVariant = 'spaced' | 'joined'

const SEGMENT_STYLE: Record<SegmentedVariant, string> = {
  spaced: 'py-2 rounded border text-sm',
  joined: 'px-2 py-0.5',
}

const SELECTED_STYLE: Record<SegmentedVariant, string> = {
  spaced: 'bg-accent text-accent-fg border-accent',
  joined: 'bg-accent text-accent-fg',
}

const UNSELECTED_STYLE: Record<SegmentedVariant, string> = {
  spaced: 'border-edge text-content hover:bg-surface2',
  joined: 'text-muted hover:bg-surface2',
}

/**
 * A row of mutually-exclusive choices — an inline alternative to a `Select` for two to four short options,
 * where showing every choice at once beats hiding them behind a dropdown.
 *
 * A primitive rather than a one-off, because it is never one control: the theme picker and the field-path
 * notation picker are the same markup and identical class strings, and writing them twice is exactly the
 * fan-out the "keep the control vocabulary small" rule exists to stop.
 *
 * `role="radiogroup"` + `role="radio"` rather than native inputs because the visual is a button row; the
 * ARIA is what makes it announce correctly. Keyboard support comes free — these are real `<button>`s, so
 * each is tabbable and activates on Enter/Space.
 */
export function SegmentedControl<T extends string>({
  label,
  options,
  value,
  onChange,
  variant = 'spaced',
}: {
  label: string
  options: readonly SegmentedOption<T>[]
  value: T
  onChange: (value: T) => void
  variant?: SegmentedVariant
}) {
  const group =
    variant === 'joined'
      ? 'flex overflow-hidden rounded border border-edge text-xs'
      : `grid gap-2 ${GRID_COLS[options.length] ?? 'grid-cols-3'}`

  return (
    <div role="radiogroup" aria-label={label} className={group}>
      {options.map((option) => {
        const active = value === option.value
        return (
          <button
            key={option.value}
            role="radio"
            aria-checked={active}
            title={option.title}
            data-testid={option.testId}
            onClick={() => onChange(option.value)}
            className={`transition-colors ${SEGMENT_STYLE[variant]} ${
              active ? SELECTED_STYLE[variant] : UNSELECTED_STYLE[variant]
            }`}
          >
            {option.label}
          </button>
        )
      })}
    </div>
  )
}
