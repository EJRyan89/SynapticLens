// Holds every action a workflow runs to a full-length commit SHA, with the release it names in a comment beside it:
//
//   uses: actions/checkout@<40 hex> # v7.0.1
//
// **The repository setting is the enforcement and this is the early warning.** "Require actions to be pinned to a
// full-length commit SHA" refuses an unpinned action when the run starts on GitHub, which is the most expensive
// place to learn it — a pushed commit, a runner allocated, a red pull request. This refuses it in the parity
// group, before anything is pushed.
//
// **The comment is required, not decorative.** It is what Dependabot reads to know which release a SHA stands
// for, and it rewrites hash and comment together in its update; without one, its pull request reads as one hash
// replacing another, which is the review a SHA pin would otherwise make unreadable. A full `vX.Y.Z` rather than
// a major, because the SHA names one release and a comment saying `v7` would stay true while the hash moved.
//
// Textual on purpose, like the reader in check-workflow-rules.mjs: it runs in the parity group with no
// `npm ci`, so it may import nothing. It reads every `uses:` key wherever it sits — step or reusable-workflow
// job — and refuses any reference it does not recognise rather than passing it, so a `docker://` image or a
// quoted form fails loudly instead of slipping past.

const PINNED = /^[\w.-]+\/[\w./-]+@[0-9a-f]{40}\s+#\s*v\d+\.\d+\.\d+\s*$/

const USES = /^\s*(?:-\s+)?uses:\s*(.*)$/

/**
 * One problem string per `uses:` line in `text` that is neither a local action (`./…`) nor pinned to a
 * 40-character commit SHA followed by a `# vX.Y.Z` comment. Each names `file`, the 1-based line and the value.
 */
export function findUnpinnedActions(text, file) {
  const problems = []
  for (const [n, line] of text.split(/\r?\n/).entries()) {
    const match = USES.exec(line)
    if (!match) continue
    const value = match[1].trim()
    if (value.startsWith('./')) continue
    if (!PINNED.test(value)) {
      problems.push(
        `${file}:${n + 1}  uses ${value || '(nothing)'} — not pinned to a commit SHA with a # vX.Y.Z comment`,
      )
    }
  }
  return problems
}
