import type { InputHTMLAttributes, MouseEventHandler, ReactNode } from 'react'

interface FieldProps {
  label: ReactNode
  className?: string
  children?: ReactNode
}

/** Labeled form-field wrapper: a stacked label + control. */
export function Field({ label, className = '', children }: FieldProps) {
  return (
    <label className={`flex flex-col gap-1 ${className}`}>
      <span className="text-muted">{label}</span>
      {children}
    </label>
  )
}

type CheckboxVariant = 'row' | 'chip'

interface CheckboxProps extends Omit<
  InputHTMLAttributes<HTMLInputElement>,
  'onMouseEnter' | 'onMouseLeave'
> {
  label: ReactNode
  variant?: CheckboxVariant
  /** Typed for the `<label>`, which is where these land — see the destructuring note below. */
  onMouseEnter?: MouseEventHandler<HTMLLabelElement>
  onMouseLeave?: MouseEventHandler<HTMLLabelElement>
}

// Whole class names in a lookup, never interpolated — Tailwind's scanner reads source text, so a computed class
// produces no CSS and the style silently vanishes. Same discipline as Button's VARIANTS and ListButton's.
const BOX_VARIANTS: Record<CheckboxVariant, string> = {
  row: 'flex items-center gap-2',
  chip: 'inline-flex cursor-pointer select-none rounded border px-2 py-0.5 text-xs',
}

// Styled from `has-[:checked]` / `has-[:disabled]` rather than from a prop read in JS: the native input inside
// stays the source of truth for state and keyboard behaviour, and the label is styling laid over it. The checked
// background is a token, not a blend, so the contrast gate measures it — and, being opaque, it reads the same on
// the `--bg` of the Generator and Validator pickers as on the `--surface` of the settings dialog.
const CHIP_STATE =
  'border-edge text-muted hover:bg-surface2 has-[:checked]:border-accent has-[:checked]:bg-surface-selected ' +
  'has-[:checked]:text-content has-[:disabled]:cursor-not-allowed has-[:disabled]:opacity-50 ' +
  'has-[:disabled]:hover:bg-transparent'

/**
 * Inline checkbox + label. Extra props (checked, onChange, aria-label, …) go to the input.
 *
 * `variant="chip"` renders the same control as a compact toggle chip — the box itself hidden, the label carrying
 * the selected state. It exists because the conformance target picker offers ten profiles in a 280px sidebar,
 * where a column of prose labels wraps to three lines each; chips fit four to a row.
 *
 * **The native `<input type="checkbox">` stays**, hidden with `sr-only` rather than replaced by a styled button.
 * A `<button aria-pressed>` would have been fewer lines and would have changed the control's role, breaking every
 * query written against it — the renderer suite and the smoke drivers being two separate places to fix, and only
 * `-Group smoke` finding the second. Keeping the input also keeps focus, keyboard activation and the accessible
 * name for free.
 */
export function Checkbox({
  label,
  variant = 'row',
  className = '',
  // Presentation-facing props go to the `<label>`, not to the input inside it. For the chip variant the input is
  // `sr-only`, so a tooltip or a hover handler attached to it would never fire — and a disabled input fires no
  // pointer events in any variant. The label is the element the user is actually pointing at.
  title,
  onMouseEnter,
  onMouseLeave,
  ...rest
}: CheckboxProps) {
  return (
    <label
      className={`${BOX_VARIANTS[variant]} ${variant === 'chip' ? CHIP_STATE : ''} ${className}`}
      title={title}
      onMouseEnter={onMouseEnter}
      onMouseLeave={onMouseLeave}
    >
      <input type="checkbox" className={variant === 'chip' ? 'sr-only' : ''} {...rest} />
      <span className={variant === 'chip' ? '' : 'text-muted'}>{label}</span>
    </label>
  )
}
