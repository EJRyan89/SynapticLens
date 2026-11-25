// Turns `git worktree list --porcelain` and a couple of per-tree git reads into the survey the orchestration hub
// prints. Pure: every git call lives in fleet.mjs, so the parsing — the only part with edge cases — is testable
// without a repository. See .claude/skills/orchestrate/SKILL.md for what the hub does with the answer.

/** Counts the non-blank lines of git porcelain output; `''` is zero entries, not one. */
const countEntries = (text) => text.split('\n').filter((line) => line.trim() !== '').length

/** Reads `git rev-list --left-right --count base...branch` as `[behind, ahead]`, defaulting to `[0, 0]`. */
const parseDivergence = (text) => {
  const parts = (text ?? '').trim().split(/\s+/).filter(Boolean)
  if (parts.length !== 2) {
    return [0, 0]
  }

  const numbers = parts.map((part) => Number.parseInt(part, 10))
  return numbers.every(Number.isFinite) ? numbers : [0, 0]
}

/**
 * Every worktree of the repository, in git's own order — the first is always the main checkout, which is what
 * lets the hub identify itself without being told its own path. A detached worktree gets a null branch rather
 * than being dropped, so an unexpected state is visible instead of silently absent.
 */
export function parseWorktrees(porcelain) {
  const trees = []
  for (const raw of porcelain.split('\n')) {
    const line = raw.trim()
    if (line.startsWith('worktree ')) {
      trees.push({ path: line.slice('worktree '.length), branch: null })
    } else if (line.startsWith('branch ') && trees.length > 0) {
      trees[trees.length - 1].branch = line.slice('branch '.length).replace(/^refs\/heads\//, '')
    }
  }

  return trees
}

/**
 * The `git status` pathspecs that leave out every other worktree nested inside `tree` — which is every task
 * worktree, for the hub. Each is a checkout of its own: its edits are its row's dirt, never the hub's. The hub's
 * `.gitignore` already hides them, but the count should not depend on it, since a hub still on an older `main`
 * would otherwise report each tree as one untracked entry and read as dirty.
 */
export function nestedTreeExcludes(tree, worktrees, platform = process.platform) {
  const forward = (value) => value.replaceAll('\\', '/').replace(/\/+$/, '')
  const comparable = (value) =>
    platform === 'win32' ? forward(value).toLowerCase() : forward(value)
  const base = comparable(tree.path)
  return worktrees
    .filter((other) => other !== tree && comparable(other.path).startsWith(`${base}/`))
    .map((other) => `:(exclude)${forward(other.path).slice(base.length + 1)}`)
}

/**
 * Joins the worktree list to each tree's dirty count and divergence from the base branch, and names the state the
 * hub acts on: an unmerged tree is `ready to merge` only when it is also clean, because uncommitted work is work
 * whose author is not finished with it.
 */
export function buildFleetRows({ worktrees, statusByPath, divergenceByPath }) {
  return worktrees.map((tree, index) => {
    const isHub = index === 0
    const dirty = countEntries(statusByPath[tree.path] ?? '')
    const [behind, ahead] = parseDivergence(divergenceByPath[tree.path])

    return {
      branch: tree.branch,
      path: tree.path,
      isHub,
      dirty,
      ahead,
      behind,
      // The hub never rebases: it is the thing others rebase onto.
      needsRebase: !isHub && behind > 0,
      state: describeState({ isHub, dirty, ahead }),
    }
  })
}

/** The one-word verdict per tree; the hub is called out first so its dirt never reads as feature work. */
function describeState({ isHub, dirty, ahead }) {
  if (isHub) {
    return 'hub'
  }

  if (dirty > 0) {
    return 'in progress'
  }

  return ahead > 0 ? 'ready to merge' : 'no commits'
}
