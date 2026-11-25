/**
 * The five characters a message uses to separate its own parts, as declared by its `MSH` header. HL7 does not
 * fix them: `MSH-1` is the field separator and `MSH-2` carries the other four, so a reader that assumes `|^~\&`
 * is reading a convention rather than the message.
 */
export type Hl7Delimiters = {
  /** `MSH-1` — separates fields, and is itself the value of MSH-1. */
  field: string
  /** `MSH-2.1` — separates the components of one field. */
  component: string
  /** `MSH-2.2` — separates repetitions of one field. */
  repetition: string
  /** `MSH-2.3` — opens and closes an escape sequence, e.g. `\.br\`. */
  escape: string
  /** `MSH-2.4` — separates the subcomponents of one component. */
  subcomponent: string
}

/**
 * What the standard suggests, and what every message this project generates uses. Applied per position rather
 * than as a block: a header declaring only two encoding characters still gets defaults for the other two.
 */
export const DEFAULT_DELIMITERS: Hl7Delimiters = {
  field: '|',
  component: '^',
  repetition: '~',
  escape: '\\',
  subcomponent: '&',
}

/**
 * Read a message's delimiters out of its own header, falling back to {@link DEFAULT_DELIMITERS} where the text
 * does not declare them. `raw` is the whole message, of which only the first line matters.
 *
 * **This mirrors the backend's `Hl7Parser.DetectEncoding` clause for clause** — the same length guard, the same
 * `raw[3]` field separator, the same "up to the next field separator, else four characters" reading of MSH-2,
 * and the same per-position defaulting. Nothing but that sentence and the tests on either side couples them,
 * which is the footing `segmentOccurrenceIndex` is already on against `Hl7Validator.SegmentOccurrences`: if one
 * changes, change both.
 */
export function detectDelimiters(raw: string): Hl7Delimiters {
  if (raw.length < 8 || !raw.startsWith('MSH')) {
    return DEFAULT_DELIMITERS
  }

  const field = raw[3]
  const rest = raw.slice(4)
  const encEnd = rest.indexOf(field)
  const enc = encEnd >= 0 ? rest.slice(0, encEnd) : rest.slice(0, 4)

  return {
    field,
    component: enc[0] ?? DEFAULT_DELIMITERS.component,
    repetition: enc[1] ?? DEFAULT_DELIMITERS.repetition,
    escape: enc[2] ?? DEFAULT_DELIMITERS.escape,
    subcomponent: enc[3] ?? DEFAULT_DELIMITERS.subcomponent,
  }
}
