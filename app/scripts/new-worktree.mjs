// Creates a task worktree: `npm run worktree -- <kind>/<name>` makes branch <kind>/<name> from main, checked out
// at .claude/worktrees/<kind>-<name> in the hub. Runs from the hub or from any worktree of it; the tree always
// lands in the hub. The workflow it serves is in .claude/skills/orchestrate/SKILL.md.
//
// **It refuses unless the hub ignores .claude/worktrees/.** A tree created while the hub does not is untracked
// noise in the hub's status at best, and at worst an entire checkout fed to every check that lists untracked
// files — so the precondition is checked here, where it can stop the tree existing, rather than discovered
// later in a gate run. The hub's *effective* rules are what is asked, because they are what its status reads:
// a clone where Claude Code has written the pattern into `.git/info/exclude` already ignores the trees.
// Whether the tracked `.gitignore` says so for every clone is check-worktree-layout.mjs's question.
//
// Imports node's builtins and its siblings only, because it is run from a hub or worktree before anyone has
// installed anything.
import { spawnSync } from 'node:child_process'
import { existsSync } from 'node:fs'
import { join } from 'node:path'
import { gitRepository } from './lib/hub-guard.mjs'
import { WORKTREES_DIR, parseTask } from './lib/worktree-layout.mjs'

const BASE = 'main'

function refuse(message) {
  console.error(`npm run worktree: ${message}`)
  process.exit(1)
}

const task = parseTask(process.argv[2])
if (task.error !== undefined) {
  refuse(task.error)
}

const checkout = gitRepository.checkoutOf(process.cwd())
if (checkout === null) {
  refuse('run this inside the SynapticLens hub or one of its worktrees')
}
const { hub } = checkout
const git = (...args) =>
  spawnSync('git', ['-C', hub, ...args], { encoding: 'utf8', windowsHide: true })

if (git('check-ignore', '-q', '--no-index', '--', task.folder).status !== 0) {
  refuse(
    `the hub does not ignore ${WORKTREES_DIR}/, so a tree there would be untracked noise in the ` +
      `hub and read by every check that lists untracked files. Update the hub to a main that ignores it ` +
      '(`git switch main && git pull --ff-only`), then run this again.',
  )
}
const path = join(hub, task.folder)
if (existsSync(path)) {
  refuse(`${path} already exists — retire that worktree first, or pick another name`)
}
if (git('show-ref', '--verify', '--quiet', `refs/heads/${task.branch}`).status === 0) {
  refuse(`branch ${task.branch} already exists — retire it first, or pick another name`)
}

const created = spawnSync(
  'git',
  ['-C', hub, 'worktree', 'add', '--no-track', '-b', task.branch, task.folder, BASE],
  {
    stdio: 'inherit',
    windowsHide: true,
  },
)
if (created.status !== 0) {
  refuse(`git worktree add failed (exit ${created.status})`)
}

console.log('')
console.log(`Created ${path} on ${task.branch} from ${BASE}.`)
console.log(
  'Enter it before the first edit — in Claude Code, EnterWorktree with that path — and run `npm ci`',
)
console.log(
  'in its app/ before anything that needs a dependency: a new worktree holds tracked files only.',
)
