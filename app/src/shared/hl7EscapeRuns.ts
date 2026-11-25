import type { Hl7Delimiters } from './hl7Delimiters.js'
import { escapeName } from './hl7EscapeNames.js'
import { splitSegmentFields } from './hl7FieldPath.js'

/**
 * Where the escape sequences are in a piece of HL7 text, and what each of them is called — the scan behind both
 * of `MessageViewer`'s views.
 *
 * **It exists as one module because there are two callers.** The raw view walks whole lines and the parsed tree
 * walks a single field value, and the two would otherwise each carry their own idea of where a sequence starts
 * and stops. That idea has two traps in it already (`docs/guidelines/code-review.md`): a run bounded by "the
 * next matching character" swallows the delimiter between two stray escape characters, and a scan that enters
 * `MSH-2` opens a run inside the field that declares the escape character. A second copy would have to earn
 * both again.
 *
 * **Naming, not decoding.** A run carries the text exactly as it appears, escape delimiters included, and the
 * name sits beside it — nothing here rewrites `\.br\` into a line break. Both views promise the message
 * verbatim, so what is on screen does not change; only what the reader is told about it does.
 */
export type Hl7TextRun =
  /** Ordinary text, which for the raw view still contains the delimiters it colours separately. */
  | { kind: 'data'; text: string }
  /**
   * One escape sequence, `text` including both escape characters. `name` is null for a sequence that is
   * well-formed but that no edition defines — it is structurally an escape either way, so it keeps whatever
   * the caller does with a run, and only the caption is withheld.
   */
  | { kind: 'escape'; text: string; name: string | null }

/**
 * Where a well-formed escape sequence starting at `at` closes, or `-1` when nothing there does.
 *
 * A sequence is the escape character, at least one character, and the escape character again — `\.br\`, `\F\`,
 * `\Xdd..\`. The bound is that **no delimiter may appear inside**, which is what the standard's own grammar
 * says and is also the guard that matters here: a scanner that opens a run and hunts for a close without one
 * swallows the rest of the line, delimiters included, into a single colour.
 */
function escapeSequenceEnd(text: string, at: number, delimiters: Hl7Delimiters): number {
  for (let i = at + 1; i < text.length; i++) {
    const ch = text[i]
    if (ch === delimiters.escape) {
      return i > at + 1 ? i : -1
    }
    if (
      ch === delimiters.field ||
      ch === delimiters.component ||
      ch === delimiters.repetition ||
      ch === delimiters.subcomponent
    ) {
      return -1
    }
  }
  return -1
}

/**
 * Split `text` into alternating data and escape runs, over the delimiters the message itself declared
 * (`detectDelimiters`) rather than the conventional `|^~\&`.
 *
 * Anything that is not a well-formed sequence stays *inside* its data run rather than ending one — a lone
 * escape character is malformed text, not a boundary — so the runs concatenate back to `text` exactly, and a
 * value with nothing to name comes back as a single run.
 */
export function splitEscapeRuns(text: string, delimiters: Hl7Delimiters): Hl7TextRun[] {
  const runs: Hl7TextRun[] = []
  let data = ''

  const flushData = () => {
    if (data) {
      runs.push({ kind: 'data', text: data })
      data = ''
    }
  }

  for (let i = 0; i < text.length;) {
    const close = text[i] === delimiters.escape ? escapeSequenceEnd(text, i, delimiters) : -1
    if (close < 0) {
      data += text[i]
      i++
      continue
    }

    flushData()
    // The name is looked up from the body — what sits *between* the delimiters — so `\.br\` is asked about as
    // `.br`. Doing it here rather than at the call sites is what keeps that offset in one place.
    runs.push({
      kind: 'escape',
      text: text.slice(i, close + 1),
      name: escapeName(text.slice(i + 1, close)),
    })
    i = close + 1
  }

  flushData()
  return runs
}

/**
 * The recognised escape sequences a message carries, each once, in the order they first appear — what the viewer's
 * escape legend lists, in both of its views.
 *
 * **One list for both views is what keeps them naming the same things.** It walks the message the way the parsed
 * tree does — field by field, so `MSH-2` is a value of its own and the escape character it declares never opens a
 * run — and the raw view's scan is held to the same answer by the viewer's tests. A sequence no edition names is
 * left out rather than listed without a name, the same silence the viewer keeps for it everywhere else.
 */
export function namedEscapes(
  segments: readonly string[],
  delimiters: Hl7Delimiters,
): { text: string; name: string }[] {
  const named = new Map<string, string>()
  for (const segment of segments) {
    for (const field of splitSegmentFields(segment, delimiters).slice(1)) {
      for (const run of splitEscapeRuns(field, delimiters)) {
        if (run.kind === 'escape' && run.name !== null && !named.has(run.text)) {
          named.set(run.text, run.name)
        }
      }
    }
  }
  return [...named].map(([text, name]) => ({ text, name }))
}
