// Which checkout a directory is in, and the hub it belongs to. Task worktrees are nested in the hub at
// `.claude/worktrees/<kind>-<name>`, so "the nearest `.git` above this path" names the wrong checkout half the time;
// git's own answer is asked instead.
//
// Imports node's builtins only: the worktree-creation command runs it before anyone has installed anything.
import { spawnSync } from 'node:child_process'
import { existsSync, statSync } from 'node:fs'
import path from 'node:path'

/** Runs git in `cwd`, never throwing: a directory git refuses is an answer, not a crash. */
function runGit(cwd, args) {
  const result = spawnSync('git', ['-C', cwd, ...args], { encoding: 'utf8', windowsHide: true })
  return { code: result.status ?? -1, stdout: result.stdout ?? '' }
}

/** The nearest directory at or above `target` that exists, so a path not yet created still has a checkout. */
function nearestExisting(target) {
  let directory = target
  for (;;) {
    if (existsSync(directory) && statSync(directory).isDirectory()) {
      return directory
    }
    const parent = path.dirname(directory)
    if (parent === directory) {
      return null
    }
    directory = parent
  }
}

/** One spelling per location, so a path git printed and one node built can be compared. */
function samePath(left, right, platform) {
  const canonical = (value) => {
    const forward = value.replaceAll('\\', '/').replace(/\/+$/, '')
    return platform === 'win32' ? forward.toLowerCase() : forward
  }
  return canonical(left) === canonical(right)
}

/**
 * `{ toplevel, hub, isHub }` for the checkout holding `directory`: its own top level, the main worktree — the
 * hub — it belongs to, and whether the two are the same. Null outside a repository, in a bare one, which has
 * no main worktree, and in a linked worktree of a repository whose git directory is kept elsewhere, which records
 * none.
 */
export function checkoutOf(directory, platform = process.platform) {
  const existing = nearestExisting(path.resolve(directory))
  if (existing === null) {
    return null
  }
  const result = runGit(existing, [
    'rev-parse',
    '--path-format=absolute',
    '--show-toplevel',
    '--git-common-dir',
    '--git-dir',
  ])
  const [toplevel, common, own] = result.stdout.split(/\r?\n/)
  if (result.code !== 0 || !toplevel || !common || !own) {
    return null
  }
  // The main worktree is the parent of the common git directory. A repository that keeps its git directory
  // elsewhere records no main worktree at all — `git worktree list` names the git directory in its place — so
  // the hub is known there only from inside it, where the checkout's own git directory is the common one.
  const hub =
    path.posix.basename(common) === '.git'
      ? path.posix.dirname(common)
      : samePath(own, common, platform)
        ? toplevel
        : null
  return hub === null ? null : { toplevel, hub, isHub: samePath(toplevel, hub, platform) }
}
