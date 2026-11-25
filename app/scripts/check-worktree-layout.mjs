// Fails (exit 1) when the hub could not hold task worktrees without its own tools reading them, or them reading
// it: .claude/worktrees/ not ignored by the tracked .gitignore, a root package.json with dependencies, or an
// .editorconfig that does not stop the lookup at the checkout's root. app/scripts/lib/worktree-layout.mjs says
// why each one leaks.
//
// Run via `npm run workflows:check` (the `parity` group), which does no `npm ci` — so this imports nothing
// beyond node's builtins and its own sibling, and check-parity-imports.mjs holds it to that.
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import {
  WORKTREES_DIR,
  findWorktreeLayoutProblems,
  gitignoreIgnoresWorktrees,
} from './lib/worktree-layout.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const read = (name) => {
  try {
    return readFileSync(join(repoRoot, name), 'utf8')
  } catch {
    return null
  }
}

const worktreesIgnored = gitignoreIgnoresWorktrees(read('.gitignore') ?? '')
if (worktreesIgnored === null) {
  console.error('Worktree layout check could not run git to read the .gitignore rule.')
  process.exit(1)
}

const problems = findWorktreeLayoutProblems({
  worktreesIgnored,
  rootPackageJsonText: read('package.json') ?? '',
  editorconfigText: read('.editorconfig'),
})

if (problems.length > 0) {
  console.error(`Worktree layout check failed — ${problems.length} issue(s):`)
  for (const problem of problems) {
    console.error(`  ${problem}`)
  }
  process.exit(1)
}
console.log(
  `Worktree layout check passed — the hub can hold task worktrees under ${WORKTREES_DIR}/.`,
)
