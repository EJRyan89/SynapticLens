// Measures the documentation set, so "are the docs drifting?" is a number rather than an occasional reading.
//
// **Reports, never fails.** Every figure here is a judgement call — a long row can be a hard subject rather
// than a bloated one — so a threshold would either be arbitrary or would delete the measurements first, which
// is the trap `coding-guidelines.md` already names about comment length. The one figure that *is* gated lives
// elsewhere: `check-ai-config.mjs` holds CLAUDE.md under Codex's project-instruction default.
//
// Pure: filesystem facts arrive as data, the same arrangement as gate-inventory.mjs and ai-config.mjs, so the
// arithmetic is unit-tested rather than reachable only by having a documentation tree.

/** A markdown table row: starts with a pipe, and is not the `|---|` separator. */
const TABLE_ROW = /^\|(?!\s*:?-+:?\s*\|)/

/** Single-asterisk italic, outside code spans — the convention these documents are written in. */
const ITALIC_STAR = /(?<![*\w])\*(?!\*)([^*\n`]{1,80})\*(?!\*)/g

/** Underscore italic, which is what Prettier rewrites the above into. */
const ITALIC_UNDERSCORE = /(?<![_\w])_(?!_)([^_\n`]{1,80})_(?!_)/g

/**
 * Phrasings that narrate the document's own past rather than stating what holds. Deliberately a small,
 * literal set: a wider one would match the measurements and rejected alternatives that are supposed to stay.
 *
 * **An indicator, not a defect count.** "A contract the backend no longer serves" describes a hypothetical
 * failure rather than this document's history, and no pattern separates the two — that needs a reader. Treat a
 * rising count as somewhere to look, never as a number to drive to zero.
 */
const HISTORY_MARKERS = [
  /\bno longer\b/gi,
  /\bused to\b/gi,
  /\bfor a time\b/gi,
  /\bthis replaces\b/gi,
  /\bsupersedes its\b/gi,
  /\bdid not work\b/gi,
]

/**
 * Strips fenced blocks, code spans and double-quoted phrases.
 *
 * The quotes are the use/mention distinction, and it is load-bearing here: the rule forbidding these phrases
 * has to name them, so `no "no longer", no "used to"` would otherwise report the very sentence that bans them.
 * A phrase in quotation marks is being mentioned, not used.
 */
function withoutCode(text) {
  return text
    .replace(/```[\s\S]*?```/g, '')
    .replace(/`[^`\n]*`/g, '')
    .replace(/"[^"\n]{0,120}"/g, '')
}

/** The p-th percentile of an ascending array, nearest-rank, or 0 for an empty one. */
export function percentile(ascending, p) {
  if (ascending.length === 0) {
    return 0
  }
  const rank = Math.ceil((p / 100) * ascending.length)
  return ascending[Math.min(Math.max(rank, 1), ascending.length) - 1]
}

/**
 * One document's figures: `{ path, bytes, lines, tableRows, medianRow, p90Row, maxRow, historyMarkers,
 * italicStar, italicUnderscore }`.
 *
 * `bytes` counts UTF-8, because that is what a byte limit means; `lines` counts newlines, so a file not ending
 * in one still reports the lines it has.
 */
export function measureDocument(path, text) {
  const rowLengths = text
    .split('\n')
    .filter((line) => TABLE_ROW.test(line))
    .map((line) => line.length)
    .sort((a, b) => a - b)

  const prose = withoutCode(text)
  const count = (re) => (prose.match(re) ?? []).length

  return {
    path,
    bytes: Buffer.byteLength(text, 'utf8'),
    lines: text === '' ? 0 : text.split('\n').length,
    tableRows: rowLengths.length,
    medianRow: percentile(rowLengths, 50),
    p90Row: percentile(rowLengths, 90),
    maxRow: rowLengths.length === 0 ? 0 : rowLengths[rowLengths.length - 1],
    historyMarkers: HISTORY_MARKERS.reduce((n, re) => n + count(re), 0),
    italicStar: count(ITALIC_STAR),
    italicUnderscore: count(ITALIC_UNDERSCORE),
  }
}

/** Every document's figures plus a `total` row, given `[{ path, text }]`. */
export function measureAll(documents) {
  const rows = documents.map(({ path, text }) => measureDocument(path, text))
  const sum = (key) => rows.reduce((n, row) => n + row[key], 0)
  return {
    rows,
    total: {
      bytes: sum('bytes'),
      lines: sum('lines'),
      tableRows: sum('tableRows'),
      historyMarkers: sum('historyMarkers'),
      italicStar: sum('italicStar'),
      italicUnderscore: sum('italicUnderscore'),
    },
  }
}
