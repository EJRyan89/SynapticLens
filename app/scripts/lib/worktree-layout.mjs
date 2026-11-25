// Where task worktrees live, and what has to hold for them to live there. They are nested in the hub, at
// `.claude/worktrees/<kind>-<name>` — where Claude Code's EnterWorktree and the desktop app put session worktrees
// too — so the hub's own tools must never read them as part of the hub. .claude/skills/orchestrate/SKILL.md has
// the layout and its trade-offs.
//
// Imports node's builtins only: the worktree-creation command and the layout gate both run where no `npm ci`
// has happened, and check-parity-imports.mjs holds the gate to that.
import { spawnSync } from 'node:child_process'
import { existsSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

/** Repo-relative home of every task worktree, ignored by the hub's `.gitignore`. */
export const WORKTREES_DIR = '.claude/worktrees'

/** A branch `<kind>/<name>`: lowercase words, so the folder name `<kind>-<name>` is the same task. */
const TASK = /^([a-z]+)\/([a-z0-9][a-z0-9-]*)$/

/**
 * Reads the one argument the worktree-creation command takes, `<kind>/<name>`, into the branch and the folder
 * under {@link WORKTREES_DIR}; `{ error }` when it is not that shape.
 */
export function parseTask(argument) {
  const match = TASK.exec(argument ?? '')
  if (match === null) {
    return {
      error:
        `expected <kind>/<name> — lowercase, such as feat/hl7-batch or fix/ack-timeout — got ` +
        `${argument === undefined ? 'nothing' : `'${argument}'`}`,
    }
  }
  return { branch: argument, folder: `${WORKTREES_DIR}/${match[1]}-${match[2]}` }
}

/**
 * Whether `directory` is a checkout of its own — a worktree nested in the hub, or any other repository — rather
 * than part of the one being walked. A tool walking the disk from a repository's root must stop at one: its
 * files belong to another branch, so a finding there is about work the hub is not doing.
 */
export function isOtherCheckout(directory) {
  return existsSync(join(directory, '.git'))
}

/**
 * Whether `gitignoreText`, on its own, ignores a file inside a task worktree — the question about the *tracked*
 * rule, which is the one every clone receives.
 *
 * Asked in a scratch repository holding nothing but that text, with no global or system configuration, because
 * the hub's own answer mixes in what only this clone has: Claude Code writes a `.claude/worktrees/` pattern into
 * the shared `.git/info/exclude` when it creates a worktree, and a personal excludes file can say anything. Either
 * would let the line go missing from `.gitignore` with this check green on that machine and red in CI. A probe
 * file rather than the directory, because a pattern covering one spelling of the directory would pass on it and
 * still miss the trees inside. Null when git cannot be run at all.
 */
export function gitignoreIgnoresWorktrees(gitignoreText) {
  const scratch = mkdtempSync(join(tmpdir(), 'sl-worktree-layout-'))
  try {
    const emptyConfig = join(scratch, 'empty-gitconfig')
    writeFileSync(emptyConfig, '')
    const env = Object.fromEntries(
      Object.entries(process.env).filter(([key]) => !key.startsWith('GIT_')),
    )
    Object.assign(env, { GIT_CONFIG_GLOBAL: emptyConfig, GIT_CONFIG_NOSYSTEM: '1' })
    const repo = join(scratch, 'repo')
    const git = (...args) => spawnSync('git', args, { env, encoding: 'utf8', windowsHide: true })
    if (git('init', '--quiet', repo).status !== 0) {
      return null
    }
    writeFileSync(join(repo, '.gitignore'), gitignoreText)
    const probe = `${WORKTREES_DIR}/feat-probe/src/file.cs`
    const { status } = git('-C', repo, 'check-ignore', '-q', '--no-index', '--', probe)
    return status === 0 ? true : status === 1 ? false : null
  } finally {
    rmSync(scratch, { recursive: true, force: true })
  }
}

/** The dependency fields npm reads from a package.json. */
const DEPENDENCY_FIELDS = [
  'dependencies',
  'devDependencies',
  'optionalDependencies',
  'peerDependencies',
  'bundleDependencies',
  'bundledDependencies',
]

/**
 * Everything about the hub that would let a nested worktree read or be read by it, as human-readable failures.
 *
 * - `worktreesIgnored`: whether the hub's ignore rules cover {@link WORKTREES_DIR}. Without it every tree is
 *   untracked noise in the hub's status, and the checks that list untracked files read whole checkouts.
 * - `rootPackageJsonText`: node resolves a package by walking up from the importing file, so a nested tree
 *   whose own install is missing reaches the hub's root `node_modules` before it fails. That stays harmless
 *   only while the root package declares nothing for that folder to hold.
 * - `editorconfigText`: an `.editorconfig` lookup walks up until a file says `root = true`. Without it, a key a
 *   branch deletes from its own copy is silently supplied by the hub's — to `dotnet format`, the analyzers and
 *   Prettier alike.
 */
export function findWorktreeLayoutProblems({
  worktreesIgnored,
  rootPackageJsonText,
  editorconfigText,
}) {
  const problems = []
  if (!worktreesIgnored) {
    problems.push(
      `.gitignore: must ignore ${WORKTREES_DIR}/, or every task worktree shows in the hub's status and in each check that lists untracked files`,
    )
  }

  let rootPackage
  try {
    rootPackage = JSON.parse(rootPackageJsonText)
  } catch (error) {
    problems.push(`package.json: not valid JSON (${error.message})`)
  }
  for (const field of DEPENDENCY_FIELDS) {
    if (rootPackage?.[field] !== undefined) {
      problems.push(
        `package.json: declares ${field}; the root package must hold none, because a worktree nested in the hub resolves packages from the hub's root node_modules when its own are missing — dependencies belong in app/package.json`,
      )
    }
  }

  const preamble = (editorconfigText ?? '')
    .split(/\r?\n/)
    .filter((line) => !/^\s*([#;].*)?$/.test(line))
  const firstSection = preamble.findIndex((line) => line.trim().startsWith('['))
  const beforeSections = firstSection === -1 ? preamble : preamble.slice(0, firstSection)
  if (!beforeSections.some((line) => /^\s*root\s*=\s*true\s*$/i.test(line))) {
    problems.push(
      ".editorconfig: must set root = true before its first section, or a worktree nested in the hub also reads the hub's copy",
    )
  }
  return problems
}
