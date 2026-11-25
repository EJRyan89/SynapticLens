/**
 * Short names for the escape sequences HL7 allows inside a text field, listed in the message viewer's escape
 * legend — so `\.br\` reads as something rather than as four stray characters.
 *
 * **Sourcing.** HL7 v2.6 Chapter 2 §2.7.1 (the nine escape sequences), §2.7.2 (the two character-set forms) and
 * §2.7.6 (the eight formatting commands an FT field may carry). Cited rather than transcribed: as with
 * `hl7FieldNames`, HL7's no-cost licence permits implementing its material but not incorporating it, so every
 * name here is a **written label in the app's own voice** — sentence case, worded for a label — and not the
 * standard's own wording. `hl7EscapeNames.test.ts` enforces that shape.
 *
 * **Untranslated, deliberately**, and for the same reason the field captions are: these name the standard's own
 * vocabulary rather than speaking to the operator in prose, which is the line `CLAUDE.md` draws around i18n.
 *
 * **Two different things live here, and the standard keeps them apart.** §2.7.1 defines *escape sequences*,
 * valid wherever a text field is; §2.7.6 defines *formatting commands*, which begin with `.` and are only
 * meaningful in an **FT** field. The viewer does not know a field's data type, so a name here says what a
 * sequence **is**, never that it is valid where it was found — the raw view's job is to show what is there.
 */

/** §2.7.1's fixed single-character codes, by the character between the escape delimiters. */
const SINGLE_CHARACTER: Readonly<Record<string, string>> = {
  H: 'Start of highlighted text',
  N: 'End of highlighted text',
  F: 'Escaped field separator',
  S: 'Escaped component separator',
  T: 'Escaped subcomponent separator',
  R: 'Escaped repetition separator',
  E: 'Escaped escape character',
}

/** §2.7.1 and §2.7.2's forms that carry a payload after a leading letter. */
const WITH_PAYLOAD: Readonly<Record<string, string>> = {
  X: 'Hexadecimal data',
  Z: 'Site-defined escape',
  C: 'Single-byte character set switch',
  M: 'Multi-byte character set switch',
}

/** §2.7.6's formatting commands, keyed by the two letters after the leading `.`. */
const FORMATTING: Readonly<Record<string, string>> = {
  br: 'Line break',
  sp: 'Vertical space',
  fi: 'Word wrap on',
  nf: 'Word wrap off',
  in: 'Indent',
  ti: 'Temporary indent',
  sk: 'Skip spaces',
  ce: 'Centre the next line',
}

/**
 * Name the escape sequence whose body is `body` — the text *between* the two escape characters, so `\.br\`
 * arrives here as `.br` and `\F\` as `F`.
 *
 * Returns `null` for anything this does not recognise, which is the same silence `fieldName` keeps for a
 * position it has no caption for: a `\Q9\` that no edition defines is left out of the legend rather than given an invented name.
 */
export function escapeName(body: string): string | null {
  if (body in SINGLE_CHARACTER) {
    return SINGLE_CHARACTER[body]
  }

  // A formatting command is `.` plus two letters, optionally followed by a signed count — `\.sp\`, `\.sp 2\`
  // and `\.ti-4\` are all the same command, and the count is an argument rather than part of the name.
  const formatting = /^\.([a-z]{2})(?:\s*[+-]?\d+)?$/.exec(body)
  if (formatting && formatting[1] in FORMATTING) {
    return FORMATTING[formatting[1]]
  }

  // The payload forms take at least one character after the letter: a bare `\X\` carries no data and is not
  // one of them.
  const payload = /^([XZCM])(.+)$/.exec(body)
  if (payload) {
    return WITH_PAYLOAD[payload[1]]
  }

  return null
}
