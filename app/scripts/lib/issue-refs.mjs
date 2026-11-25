// One rule, stated in docs/guidelines/coding-guidelines.md: **no tracked file cites one of this repository's issues
// or pull requests by number.** The project moves to a new public repository without this one's history, and this
// one is then deleted (docs/reference/going-public.md), so a number that names an item here names nothing there —
// or, once the new repository's own numbering reaches it, names something unrelated while reading as correct.
// State the fact the number stood for instead: what was observed, and when.
//
// Two forms, held to different scopes because only one of them is unambiguous:
//   - **Labelled** — `PR`, `pull request` or `issue` followed by `#` and digits, or a link into this repository's
//     issues or pulls. Nothing else reads that way, so it is checked in every tracked text file, strings included
//     (a gate's own failure message is where a citation is most easily missed).
//   - **Bare** — `#` and at least two digits. In code that is as often data as a citation (a message index in a title), so
//     it is checked only where text is prose: Markdown, and code comments as `comment-narration.mjs` reads them.
//     Not a citation when it follows a word character, `&`, `;`, `/`, `#` or `.` — an HTML entity, an upstream
//     `owner/repo` reference, a fragment — or when it is six or eight digits long, which is a colour.
// The two-digit floor leaves single digits alone, because "message #3" is ordinary content here. It means the
// first nine items could be cited bare without failing; every number the repository has cited is well past that.

import { commentLines } from './comment-narration.mjs'

const LABELLED = /\b(?:PRs?|pull\s+requests?|issues?)\s*#\d+\b/gi
const LINK = /SynapticLens-dev\/(?:issues|pull)\/\d+/g
const BARE = /(?<![\w&;/#.])#(\d{2,})(?![\w])/g

// The decision records in docs/adr/ are not exempt, although check-execution-times.mjs exempts them.
// A dated figure in a record shows its age; an issue number does not, and once the repository moves it names
// nothing, or something unrelated. Replacing a number with the fact it stood for swaps a reference and leaves the
// decision's substance untouched, so the rule that a record is never edited does not stand in the way.
/** Tracked files allowed to cite an issue or pull request, each with the reason it has to. */
const ISSUE_REF_EXEMPTIONS = Object.freeze({
  'app/src/__tests__/issueRefs.test.ts': 'its test, whose fixtures are citations',
})

function isColour(digits) {
  return digits.length === 6 || digits.length === 8
}

/** Labelled citations and links on one line, as `{ at, text }`. */
function labelledOn(line) {
  return [...line.matchAll(LABELLED), ...line.matchAll(LINK)].map((m) => ({
    at: m.index,
    text: m[0],
  }))
}

/**
 * Bare citations in a stretch of text, as `{ at, text, number }` with `at` relative to that stretch.
 *
 * Exported for `issue-copy.mjs`, which rewrites in a copied issue exactly the shapes this check refuses in a
 * tracked file: one matcher, so the two cannot disagree about what reads as a citation.
 */
export function bareCitations(text) {
  return [...text.matchAll(BARE)]
    .filter((m) => !isColour(m[1]))
    .map((m) => ({ at: m.index, text: m[0], number: Number(m[1]) }))
}

/** Where on each line a bare citation may appear: the whole line in Markdown, the comment part in code. */
function proseByLine(file) {
  if (file.name.toLowerCase().endsWith('.md')) {
    return file.text.split(/\r?\n/).map((text, index) => ({ line: index + 1, text }))
  }
  return commentLines(file.name, file.text)
}

/** Every citation in one file, ordered by line and then position, with no number reported twice. */
function citationsIn(file) {
  const lines = file.text.split(/\r?\n/)
  const found = []
  lines.forEach((text, index) => {
    for (const hit of labelledOn(text)) found.push({ line: index + 1, ...hit })
  })

  for (const prose of proseByLine(file)) {
    const raw = lines[prose.line - 1] ?? ''
    // The comment text is a suffix of the raw line, so its offset there puts both forms on one axis.
    const offset = Math.max(0, raw.lastIndexOf(prose.text))
    for (const hit of bareCitations(prose.text)) {
      const at = offset + hit.at
      const inside = found.some(
        (f) => f.line === prose.line && at >= f.at && at < f.at + f.text.length,
      )
      if (!inside) found.push({ line: prose.line, at, text: hit.text })
    }
  }

  return found.sort((a, b) => a.line - b.line || a.at - b.at)
}

/**
 * Every citation of this repository's issues or pull requests in `files`, as `path:line: citation` failures.
 *
 * `files` are `{ name, text }` with repo-relative POSIX paths. A file listed in the exemptions is skipped, and an
 * exemption whose file cites nothing is itself a failure — a stale exception is a place for the next one to hide.
 */
export function findIssueRefs(files, exemptions = ISSUE_REF_EXEMPTIONS) {
  const failures = []
  for (const file of files) {
    const citations = citationsIn(file)
    if (Object.hasOwn(exemptions, file.name)) {
      if (citations.length === 0) {
        failures.push(
          `${file.name}: exempt from the issue-reference check but cites nothing — remove the exemption`,
        )
      }
      continue
    }
    for (const citation of citations) {
      failures.push(`${file.name}:${citation.line}: ${citation.text}`)
    }
  }
  return failures
}
