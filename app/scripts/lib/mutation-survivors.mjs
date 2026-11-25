// Turns a Stryker JSON report into the two things a reviewer can act on: inline pull-request comments for the
// survivors GitHub will accept one on, and a summary list for the rest.
//
// **The split is not a nicety.** GitHub rejects a review comment on a line outside the diff — the whole review,
// with a 422, not just that comment. `check.ps1` selects mutants by changed *line*, which is what Google's
// published practice does too, so a survivor normally sits inside the diff — but not every report comes from
// that selection (a whole-codebase run, or one scoped by hand), and a single survivor outside the diff fails the
// whole review. Filtering here is what keeps it postable either way.
//
// Pure: every filesystem and network fact arrives as an argument, so the rules are unit-tested without a
// fixture tree or a live pull request. Same arrangement as dependabot-groups.mjs and gate-inventory.mjs.

/**
 * Marks a comment as this tool's, so a re-run recognises its own work instead of posting it again. An HTML
 * comment because GitHub renders markdown and this must not be visible to a reader.
 */
export const SURVIVOR_MARKER = '<!-- synapticlens:mutation-survivor -->'

/** How many inline comments one review may carry before the rest are summarised instead. */
const DEFAULT_CAP = 20

const toPosix = (value) => value.replaceAll('\\', '/')

/**
 * A report path (absolute, and on Windows back-slashed) as a repo-relative POSIX path, which is the only shape
 * the GitHub API accepts. Case-insensitive on the prefix alone: Windows is case-insensitive about the root
 * while the remainder must keep the casing git recorded.
 */
function toRepoRelative(absolutePath, repoRoot) {
  const path = toPosix(absolutePath)
  const root = toPosix(repoRoot).replace(/\/$/, '')
  if (path.toLowerCase().startsWith(`${root.toLowerCase()}/`)) {
    return path.slice(root.length + 1)
  }
  return path
}

/**
 * The new-side line numbers a unified-diff patch covers, which is exactly the set GitHub will accept a review
 * comment on.
 *
 * **Context lines count, not just added ones.** A comment may sit anywhere inside a hunk, and a survivor is
 * usually on a line the change *surrounds* rather than one it added — restricting to `+` lines would silently
 * discard most of the postable set and look like "there was nothing to comment on".
 *
 * A `\` line (GitHub's "No newline at end of file" marker) advances nothing and must not be counted, which is
 * the off-by-one this would otherwise carry into every comment after it.
 */
export function changedLinesFromPatch(patch) {
  const lines = []
  let current = 0
  for (const line of (patch ?? '').split('\n')) {
    const hunk = line.match(/^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@/)
    if (hunk) {
      current = Number(hunk[1])
      continue
    }
    if (line.startsWith('\\')) {
      continue
    }
    if (line.startsWith('+') || line.startsWith(' ')) {
      lines.push(current)
      current++
      continue
    }
    // A '-' line exists only on the old side, so the new-side counter does not move.
  }
  return lines
}

/** Every `Survived` mutant in the report, as repo-relative rows ordered by path then line. */
function survivorsOf(report, repoRoot) {
  const rows = []
  for (const [absolute, file] of Object.entries(report?.files ?? {})) {
    const path = toRepoRelative(absolute, repoRoot)
    for (const mutant of file?.mutants ?? []) {
      if (mutant?.status !== 'Survived') {
        continue
      }
      rows.push({
        path,
        line: mutant.location?.start?.line ?? 0,
        mutatorName: mutant.mutatorName ?? 'unknown mutation',
        replacement: mutant.replacement ?? '',
      })
    }
  }
  // Deterministic, because the cap makes ordering load-bearing: which survivors get a comment must not depend
  // on the order a JSON object happened to enumerate.
  return rows.sort((a, b) => a.path.localeCompare(b.path) || a.line - b.line)
}

/** The comment body for one survivor. Short on purpose — a reviewer reads it inline, beside the code. */
function bodyFor(survivor) {
  return (
    `**A test did not catch this change.** Stryker applied a \`${survivor.mutatorName}\`, replacing this ` +
    `with \`${survivor.replacement}\`, and the suite still passed.\n\n` +
    `If that replacement would be a real defect, something here wants a test. If it would not, the mutation ` +
    `is not worth killing — say so and move on.\n\n${SURVIVOR_MARKER}`
  )
}

/**
 * Split the report's survivors into `inline` (postable, capped) and `summarised` (everything else).
 *
 * `changedLines` maps a repo-relative POSIX path to the line numbers the diff touches. A path it does not
 * mention has no postable lines at all, which is the common case for a file changed elsewhere in its body.
 *
 * Nothing is ever dropped: `inline.length + summarised.length === total`, which is what keeps an
 * "…and N more" line honest.
 */
export function selectSurvivors(input) {
  const { report, repoRoot, changedLines = {}, cap = DEFAULT_CAP } = input
  const changed = new Map(
    Object.entries(changedLines).map(([path, lines]) => [path, new Set(lines)]),
  )

  const survivors = survivorsOf(report, repoRoot)
  const inline = []
  const summarised = []

  for (const survivor of survivors) {
    const postable = changed.get(survivor.path)?.has(survivor.line) ?? false
    if (postable && inline.length < cap) {
      inline.push({ ...survivor, body: bodyFor(survivor) })
    } else {
      summarised.push(survivor)
    }
  }

  return { inline, summarised, total: survivors.length }
}
