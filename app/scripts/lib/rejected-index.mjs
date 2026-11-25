// Keeps docs/reference/rejected.md honest: every row must point at a file that exists and quote a phrase that
// is still in it.
//
// **The anchor is the whole idea.** An index of decisions decays by the argument being rewritten while the
// index keeps describing the old one — and that decay is invisible, because both documents still read fine on
// their own. Quoting a phrase from the passage turns "is this row still true?" into a string search. It does
// not check that the row's *summary* is faithful; nothing can. It checks that the passage it summarises is
// still there, which is the failure that actually happens.
//
// Pure: filesystem facts arrive as data, the same arrangement as ai-config.mjs, so the rules are unit-tested
// rather than reachable only by arranging a documentation tree.

/** A row of the index table: `| alternative | why | source | anchor |`. */
const ROW = /^\|(.+)\|(.+)\|(.+)\|(.+)\|\s*$/

/** Strips the backticks a path or phrase is written in, plus surrounding space. */
const bare = (cell) => cell.trim().replace(/^`|`$/g, '').trim()

/**
 * The rows of the index, as `{ line, alternative, source, anchor }`.
 *
 * Deliberately textual: the question is "what does this table claim", and a Markdown parser would be a
 * dependency the parity group cannot have. Separator and header rows are skipped by shape.
 */
export function parseRejectedIndex(text) {
  const rows = []
  for (const [index, line] of text.split('\n').entries()) {
    const match = ROW.exec(line)
    if (!match || /^\|\s*:?-+:?\s*\|/.test(line)) {
      continue
    }
    const [alternative, why, source, anchor] = match.slice(1).map(bare)
    if (alternative === 'Alternative' && why === 'Why it stays rejected') {
      continue
    }
    rows.push({ line: index + 1, alternative, source, anchor })
  }
  return rows
}

/**
 * Every problem with the index, as `path: message` strings.
 *
 * `sources` maps a repo-relative path to its text, or to null where the file could not be read — absent and
 * unreadable are the same failure to a reader following the pointer.
 */
export function findRejectedIndexDrift({ indexText, sources }) {
  const failures = []
  const fail = (message) => failures.push(`docs/reference/rejected.md: ${message}`)

  const rows = parseRejectedIndex(indexText)
  if (rows.length === 0) {
    fail('names no rejected alternatives, so nothing is being kept honest')
    return failures
  }

  for (const row of rows) {
    if (row.anchor === '') {
      fail(`line ${row.line} has no anchor phrase, so nothing pins it to its argument`)
      continue
    }
    const text = sources[row.source]
    if (text === undefined || text === null) {
      fail(`line ${row.line} points at ${row.source}, which does not exist`)
      continue
    }
    if (!text.includes(row.anchor)) {
      fail(
        `line ${row.line} quotes "${row.anchor}" from ${row.source}, which no longer contains it — the argument moved or was rewritten`,
      )
    }
  }
  return failures
}
