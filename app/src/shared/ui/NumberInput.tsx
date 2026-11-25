import { useState, type ComponentPropsWithRef } from 'react'
import { Input } from './Input.jsx'

type NumberInputProps = Omit<ComponentPropsWithRef<'input'>, 'type' | 'value' | 'onChange'> &
  (
    | {
        optional?: false
        value: number
        /** Called with each number the text parses to — never with the partial text in between. */
        onValueChange: (value: number) => void
      }
    | {
        /** An empty field is a value of its own — no limit, the default — and is committed as `null`. */
        optional: true
        value: number | null
        /** Called with each number the text parses to, and with `null` when the field is emptied. */
        onValueChange: (value: number | null) => void
      }
  )

const shown = (value: number | null) => (value === null ? '' : String(value))

/** Whether the text as typed already says `value`, so a change from the caller has nothing to correct. */
const expresses = (text: string, value: number | null) =>
  value === null ? text.trim() === '' : text.trim() !== '' && Number(text) === value

/**
 * A numeric field that lets a person type the number they mean.
 *
 * A controlled `<input type="number">` wired as `onChange={(e) => set(parseFloat(e.target.value) || 1)}` rewrites
 * every prefix that does not already parse to a non-zero number — the empty field, `0`, `0.` — so typing `0.5`
 * produces `10.5`. This holds the text as typed and commits only when it parses, which is why it keeps its own
 * draft rather than rendering `value` directly. Nothing here clamps or defaults: the range is the caller's, held
 * where the value is used — a backend that reports what it cannot use, a trim that keeps at least one row — since
 * a clamp on commit would rewrite the prefix just typed.
 *
 * Text that never parses is not committed, and on blur the field shows the last committed value again, so what
 * the field says and what the caller holds cannot stay apart. An `optional` field is the one exception to "the
 * empty field commits nothing": there, empty is a value the caller holds as `null`, so it commits and stays.
 */
export function NumberInput(props: NumberInputProps) {
  const { value, onValueChange, optional, onBlur, ...rest } = props
  const [text, setText] = useState(() => shown(value))
  // Adjusted during render rather than in an effect, so a value the caller changes on its own — a source that
  // switches the timing mode, a settings seed — shows in the same paint instead of one frame late. Only a change
  // the draft does not already express is taken, which is what leaves `0.` alone while `0` is committed.
  const [seen, setSeen] = useState(value)
  if (value !== seen) {
    setSeen(value)
    if (!expresses(text, value)) setText(shown(value))
  }

  // `optional` narrows `onValueChange` along with it, which is what lets each shape keep its own signature: the
  // required field's caller is never handed a null.
  const commit = (next: number | null) => {
    setSeen(next)
    if (optional) onValueChange(next)
    else if (next !== null) onValueChange(next)
  }

  return (
    <Input
      type="number"
      value={text}
      onChange={(e) => {
        const next = e.target.value
        setText(next)
        const parsed = Number(next)
        if (next.trim() === '') {
          if (optional) commit(null)
        } else if (Number.isFinite(parsed)) {
          commit(parsed)
        }
      }}
      onBlur={(e) => {
        if (!expresses(text, value)) setText(shown(value))
        onBlur?.(e)
      }}
      {...rest}
    />
  )
}
