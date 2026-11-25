// One rule from docs/guidelines/coding-guidelines.md, held here rather than at review: **a comment does not
// narrate the sequence of changes.** "This used to X" and "previously Y" describe code that no longer exists, and
// they read as current fact to anyone who does not check the date on the commit — which is why the history goes
// to `git log` and a decision worth keeping goes to an ADR.
//
// Two phrases, chosen for precision rather than coverage. Each has one sense that is not history, and the
// exclusion is stated beside it:
//   - `used to` — except after a form of *be* or *get* ("is used to check", "get used to"), which is "use".
//   - `previously` — except hyphenated ("a previously-saved ratio"), which describes state, not history.
// `no longer` is left out on purpose: it describes runtime behaviour as often as history ("the stream no longer
// accepts writes once stopped"), so a gate on it would be argued with more than obeyed. See
// docs/reference/rejected.md.
//
// **Why a gate here when doc-metrics.mjs only reports the same phrases.** A document keeps rejected alternatives
// on purpose, and those read like history, so in the docs a count is somewhere to look. A comment has no such
// exception — the history goes to `git log`, the alternatives to `design.md` and `rejected.md` — and with the two
// exclusions below a hit is almost always real. The exception costs a rewording, which usually reads better anyway.
//
// A comment wraps at the line length, so a phrase can straddle two lines. Adjacent comment lines are joined before
// matching, which is the whole reason this is more than a grep. A phrase in double quotes or a code span is
// mentioned rather than used — the same use/mention rule as doc-metrics.mjs — so it is blanked before matching.

/** Where a comment starts on a line, per language family. */
const SLASH_FAMILY = new Set(['.cs', '.ts', '.tsx', '.mjs', '.cjs', '.js'])
const HASH_FAMILY = new Set(['.ps1', '.yml', '.yaml'])

const BE_OR_GET =
  /\b(?:is|are|am|be|been|being|was|were|get|gets|got|gotten|getting)\s+(?:(?:also|only|then|still|not|now|just|often|mostly)\s+)?$/i

const PHRASES = [
  {
    name: 'used to',
    pattern: /\bused\s+to\b/gi,
    allowed: (before) => BE_OR_GET.test(before),
  },
  {
    name: 'previously',
    pattern: /\bpreviously\b(?!-)/gi,
    allowed: () => false,
  },
]

/**
 * Files that cannot avoid the phrases, each with the reason. The rule's own statement needs no entry — it names
 * the phrases in code spans, which are mentions — so this is only for text a comment reader would misread.
 */
const NARRATION_EXEMPTIONS = Object.freeze({
  // Its fixtures are strings holding `//`, which a line-level reader cannot tell from a comment.
  'app/src/__tests__/commentNarration.test.ts':
    'its test, whose fixtures are the phrases themselves',
})

function extensionOf(name) {
  const dot = name.lastIndexOf('.')
  return dot < 0 ? '' : name.slice(dot).toLowerCase()
}

/**
 * The comment text on each line of a file, as `{ line, text }` with one-based line numbers. Lines holding no
 * comment are omitted, so a gap in the numbering ends a run of adjacent comment lines.
 */
export function commentLines(name, text) {
  const extension = extensionOf(name)
  const slash = SLASH_FAMILY.has(extension)
  const hash = HASH_FAMILY.has(extension)
  if (!slash && !hash) {
    return []
  }

  const open = slash ? '/*' : '<#'
  const close = slash ? '*/' : '#>'
  const lineStart = slash ? '//' : '#'
  const result = []
  let inBlock = false

  text.split(/\r?\n/).forEach((raw, index) => {
    if (inBlock) {
      const end = raw.indexOf(close)
      inBlock = end < 0
      result.push({ line: index + 1, text: end < 0 ? raw : raw.slice(0, end) })
      return
    }

    const blockStart = raw.indexOf(open)
    // A `#` comment in YAML or PowerShell starts a line or follows whitespace; `C#` and `#region` are not one.
    const lineAt = slash ? raw.indexOf(lineStart) : raw.search(/(?:^|\s)#(?!region|endregion)/)
    const starts = [blockStart, lineAt].filter((at) => at >= 0)
    if (starts.length === 0) {
      return
    }

    const at = Math.min(...starts)
    if (at === blockStart) {
      const rest = raw.slice(at + open.length)
      const end = rest.indexOf(close)
      inBlock = end < 0
      result.push({ line: index + 1, text: end < 0 ? rest : rest.slice(0, end) })
      return
    }

    result.push({ line: index + 1, text: raw.slice(at).replace(/^\s*[#/]+/, '') })
  })

  return result
}

/** Runs of consecutive comment lines, each joined into one string with a map back to its lines. */
function paragraphs(lines) {
  const runs = []
  for (const entry of lines) {
    const current = runs.at(-1)
    if (current && current.lastLine === entry.line - 1) {
      current.offsets.push({ at: current.text.length + 1, line: entry.line })
      current.text += ` ${entry.text}`
      current.lastLine = entry.line
    } else {
      runs.push({ text: entry.text, lastLine: entry.line, offsets: [{ at: 0, line: entry.line }] })
    }
  }
  return runs
}

/** Code spans and double-quoted phrases blanked to spaces, so what remains is used text and offsets still hold. */
function withoutMentions(text) {
  const blank = (span) => ' '.repeat(span.length)
  return text.replace(/`[^`]*`/g, blank).replace(/"[^"]{0,120}"/g, blank)
}

function lineAt(offsets, index) {
  let line = offsets[0].line
  for (const offset of offsets) {
    if (offset.at > index) {
      break
    }
    line = offset.line
  }
  return line
}

/**
 * Every narrating phrase in the comments of `files`, as `path:line: phrase` failures.
 *
 * `files` are `{ name, text }` with repo-relative POSIX paths; a file listed in the exemptions is skipped.
 */
export function findNarration(files, exemptions = NARRATION_EXEMPTIONS) {
  const failures = []
  for (const file of files) {
    if (Object.hasOwn(exemptions, file.name)) {
      continue
    }

    for (const run of paragraphs(commentLines(file.name, file.text))) {
      const used = withoutMentions(run.text)
      for (const phrase of PHRASES) {
        for (const match of used.matchAll(phrase.pattern)) {
          if (phrase.allowed(used.slice(0, match.index))) {
            continue
          }
          failures.push(`${file.name}:${lineAt(run.offsets, match.index)}: "${phrase.name}"`)
        }
      }
    }
  }
  return failures
}
