// The orchestration hub's survey of its worktrees: one row per checkout, what it is working on, and whether the
// hub should do something about it. Read-only — it runs git queries and prints. The workflow it serves is in
// .claude/skills/orchestrate/SKILL.md.
//
// Worktrees share one object store, so every branch resolves from the hub with no fetching and no network.
import { execFileSync } from 'node:child_process'

import { parseWorktrees, buildFleetRows, nestedTreeExcludes } from './lib/worktree-fleet.mjs'

// The branch everything integrates into. Overridable so a stacked pair of branches can be surveyed against its
// own base, but main is the case the hub is built around.
const base = process.argv[2] ?? 'main'

const git = (args, cwd) => execFileSync('git', args, { cwd, encoding: 'utf8' })

// A per-tree query can legitimately fail — a branch deleted under a worktree, a base ref that does not exist in
// this repo — and one unanswerable tree must not cost the survey the other rows.
const gitOrEmpty = (args, cwd) => {
  try {
    return git(args, cwd)
  } catch {
    return ''
  }
}

const worktrees = parseWorktrees(git(['worktree', 'list', '--porcelain']))
const statusByPath = {}
const divergenceByPath = {}

for (const tree of worktrees) {
  statusByPath[tree.path] = gitOrEmpty(
    ['status', '--porcelain', '--', '.', ...nestedTreeExcludes(tree, worktrees)],
    tree.path,
  )
  if (tree.branch) {
    const range = `${base}...${tree.branch}`
    divergenceByPath[tree.path] = gitOrEmpty(
      ['rev-list', '--left-right', '--count', range],
      tree.path,
    )
  }
}

const rows = buildFleetRows({ worktrees, statusByPath, divergenceByPath })

const columns = [
  { header: 'BRANCH', of: (row) => row.branch ?? '(detached)' },
  { header: 'STATE', of: (row) => (row.needsRebase ? `${row.state} · rebase` : row.state) },
  { header: 'AHEAD', of: (row) => String(row.ahead) },
  { header: 'BEHIND', of: (row) => String(row.behind) },
  { header: 'DIRTY', of: (row) => String(row.dirty) },
  { header: 'PATH', of: (row) => row.path },
]

const widths = columns.map((column) =>
  Math.max(column.header.length, ...rows.map((row) => column.of(row).length)),
)

const line = (cells) =>
  cells
    .map((cell, index) => cell.padEnd(widths[index]))
    .join('  ')
    .trimEnd()

console.log(line(columns.map((column) => column.header)))
for (const row of rows) {
  console.log(line(columns.map((column) => column.of(row))))
}
