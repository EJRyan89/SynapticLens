import { useId } from 'react'
import { HEX } from '../themeContrast.js'

/**
 * One colour of a palette: a swatch that opens the OS picker, the hex beside it, and a way back to the value
 * the base theme supplies.
 *
 * A primitive rather than a block inlined in the settings panel because the theme editor renders eighteen of
 * them, and a control written once in a `.map` is still a control the next screen will copy. Two inputs bound
 * to one value: `type="color"` for choosing and `type="text"` for pasting a hex somebody was given.
 *
 * **`value` may be empty**, which is not the same as a colour: it means "this token is not overridden" and the
 * base's value shows through as the placeholder. That is what makes {@link onReset} meaningful — an override is
 * removed by its key being absent, not by being set back to the base's current value, which would freeze it
 * against a later change of base.
 */
interface ColorInputProps {
  /** The token this edits, without the leading dashes — shown as the label. */
  token: string
  /** The override, or `''` when the token is not overridden. */
  value: string
  /** The base theme's value, shown when there is no override. `''` when it could not be resolved. */
  baseValue: string
  onChange: (hex: string) => void
  onReset: () => void
  resetLabel: string
  /** Rendered under the row when this token's colour fails a contrast pairing. */
  problem?: string
}

export function ColorInput({
  token,
  value,
  baseValue,
  onChange,
  onReset,
  resetLabel,
  problem,
}: ColorInputProps) {
  const id = useId()
  const overridden = value !== ''
  // The swatch must always carry a concrete colour: `type="color"` has no empty state and silently falls back
  // to black, which would show every un-overridden token as black rather than as its base.
  const shown = overridden ? value : baseValue || '#000000'

  return (
    <div>
      <div className="flex items-center gap-2">
        <input
          type="color"
          id={id}
          className="h-7 w-9 shrink-0 cursor-pointer rounded border border-edge bg-surface2"
          value={shown}
          onChange={(e) => onChange(e.target.value)}
        />
        <label htmlFor={id} className="w-44 shrink-0 truncate font-mono text-xs text-content">
          --{token}
        </label>
        <input
          type="text"
          // Typing a hex is a keystroke at a time, so most intermediate values are invalid; the field holds
          // whatever is typed and only a complete `#rrggbb` is committed. Rejecting per keystroke would make
          // the field impossible to type into.
          className={`w-24 rounded border bg-surface2 px-2 py-0.5 font-mono text-xs text-content ${
            overridden && !HEX.test(value) ? 'border-err' : 'border-edge'
          }`}
          value={overridden ? value : ''}
          placeholder={baseValue || '#______'}
          spellCheck={false}
          aria-label={`--${token}`}
          onChange={(e) => onChange(e.target.value)}
        />
        <button
          type="button"
          className="rounded border border-edge px-1.5 py-0.5 text-xs text-muted hover:bg-surface2 disabled:opacity-40"
          onClick={onReset}
          disabled={!overridden}
          // Named per token: eighteen buttons all announcing "Reset" tells a screen-reader user which action
          // this is and not which colour it applies to.
          aria-label={`${resetLabel} --${token}`}
          title={`${resetLabel} --${token}`}
        >
          {resetLabel}
        </button>
      </div>
      {problem && <p className="mt-0.5 ml-11 font-mono text-xs text-err">{problem}</p>}
    </div>
  )
}
