// @vitest-environment node
import { spawnSync } from 'node:child_process'
import { mkdirSync, mkdtempSync, realpathSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { afterAll, beforeAll, describe, expect, it } from 'vitest'
import { checkoutOf } from '../../scripts/lib/git-checkout.mjs'

// The worktree-creation command asks which hub it is in from wherever it runs, and a task worktree is nested
// inside that hub — so "which checkout holds this path" is the question a nested tree makes hard and a fake
// repository would answer for free. The suite builds real repositories with a real nested worktree.

let root: string
let hub: string
let tree: string
let gitEnv: NodeJS.ProcessEnv

function git(cwd: string, ...args: string[]) {
  const result = spawnSync('git', ['-C', cwd, ...args], { encoding: 'utf8', env: gitEnv })
  if (result.status !== 0) {
    throw new Error(`git ${args.join(' ')} failed: ${result.stderr}`)
  }
  return result.stdout.trim()
}

beforeAll(() => {
  root = realpathSync.native(mkdtempSync(join(tmpdir(), 'sl-git-checkout-')))
  hub = join(root, 'hub')
  mkdirSync(hub)
  const globalConfig = join(root, 'gitconfig')
  writeFileSync(globalConfig, '[user]\n\tname = Checkout Suite\n\temail = suite@example.invalid\n')
  gitEnv = Object.fromEntries(
    Object.entries(process.env).filter(([key]) => !key.startsWith('GIT_')),
  )
  Object.assign(gitEnv, { GIT_CONFIG_GLOBAL: globalConfig, GIT_CONFIG_NOSYSTEM: '1' })

  git(hub, 'init', '--quiet', '--initial-branch=main')
  writeFileSync(join(hub, '.gitignore'), '.claude/worktrees/\n')
  writeFileSync(join(hub, 'README.md'), 'hub\n')
  git(hub, 'add', '.')
  git(hub, 'commit', '--quiet', '-m', 'init')
  tree = join(hub, '.claude', 'worktrees', 'feat-x')
  git(hub, 'worktree', 'add', '--quiet', tree, '-b', 'feat/x', 'main')
})

afterAll(() => {
  rmSync(root, { recursive: true, force: true })
})

/** git prints forward slashes on every platform; the suite compares in that spelling. */
const forward = (value: string) => value.replaceAll('\\', '/')

describe('checkoutOf', () => {
  it('reads the hub as its own checkout and as the hub', () => {
    expect(checkoutOf(hub)).toEqual({ toplevel: forward(hub), hub: forward(hub), isHub: true })
  })

  it('reads a nested worktree as its own checkout, belonging to the hub around it', () => {
    expect(checkoutOf(tree)).toEqual({ toplevel: forward(tree), hub: forward(hub), isHub: false })
  })

  it('answers for a path that does not exist yet from the nearest directory that does', () => {
    expect(checkoutOf(join(tree, 'not', 'yet', 'made'))?.toplevel).toBe(forward(tree))
    expect(checkoutOf(join(hub, 'new-folder'))?.isHub).toBe(true)
  })

  it('resolves a relative path against the working directory', () => {
    expect(checkoutOf('.')).not.toBeNull()
    expect(checkoutOf('.')).toEqual(checkoutOf(process.cwd()))
  })

  it('is null outside any repository', () => {
    const outside = join(root, 'not-a-repo')
    mkdirSync(outside, { recursive: true })
    expect(checkoutOf(outside)).toBeNull()
  })

  it('is null in a bare repository, which has no hub', () => {
    const bare = join(root, 'bare.git')
    git(root, 'init', '--quiet', '--bare', bare)
    expect(checkoutOf(bare)).toBeNull()
  })

  // `git worktree list` names the git directory as the main worktree here, which is not a checkout at all.
  it('reads the hub of a repository whose git directory is kept elsewhere only from inside it', () => {
    const separate = join(root, 'separate')
    const gitDir = join(root, 'separate-git')
    git(root, 'init', '--quiet', '--initial-branch=main', `--separate-git-dir=${gitDir}`, separate)
    git(separate, 'commit', '--quiet', '--allow-empty', '-m', 'init')
    const linked = join(root, 'separate-linked')
    git(separate, 'worktree', 'add', '--quiet', linked, '-b', 'feat/y', 'main')
    expect(checkoutOf(separate)).toEqual({
      toplevel: forward(separate),
      hub: forward(separate),
      isHub: true,
    })
    expect(checkoutOf(linked)).toBeNull()
  })

  it('tells the hub from a nested tree under Windows path rules too', () => {
    expect(checkoutOf(hub, 'win32')?.isHub).toBe(true)
    expect(checkoutOf(tree, 'win32')?.isHub).toBe(false)
  })
})
