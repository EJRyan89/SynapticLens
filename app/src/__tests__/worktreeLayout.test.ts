// @vitest-environment node
import { spawnSync } from 'node:child_process'
import {
  existsSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  realpathSync,
  rmSync,
  writeFileSync,
} from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { afterAll, beforeAll, describe, expect, it } from 'vitest'
import {
  findWorktreeLayoutProblems,
  gitignoreIgnoresWorktrees,
  isOtherCheckout,
  parseTask,
} from '../../scripts/lib/worktree-layout.mjs'

// Task worktrees are nested in the hub, so two things have to stay true: the hub's own tools never read a tree
// as part of the hub, and nothing in a tree is quietly supplied by the hub around it. The layout gate holds the
// repository facts that decide both; the creation command refuses to make a tree while the first does not hold.

const SCRIPTS = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'scripts')
const REPO = join(SCRIPTS, '..', '..')

describe('parseTask', () => {
  it('reads <kind>/<name> into the branch and its folder under .claude/worktrees', () => {
    expect(parseTask('feat/hl7-batch')).toEqual({
      branch: 'feat/hl7-batch',
      folder: '.claude/worktrees/feat-hl7-batch',
    })
  })

  it.each([undefined, '', 'feat', 'feat/', 'Feat/x', 'feat/X', 'feat/x/y', '../x', 'feat/-x'])(
    'refuses %j',
    (argument) => {
      expect(parseTask(argument).error).toMatch(/expected <kind>\/<name>/)
    },
  )
})

// The gate judges the tracked rule alone. Claude Code writes a .claude/worktrees/ pattern into the clone's shared
// .git/info/exclude, so asking the hub itself would pass on that machine with the .gitignore line deleted.
describe('gitignoreIgnoresWorktrees', () => {
  it.each([
    ['.claude/worktrees/\n', true],
    ['node_modules/\n.claude/worktrees/\n', true],
    ['.claude/\n', true],
    ['node_modules/\n', false],
    ['.claude/worktree/\n', false],
    ['', false],
  ])('reads %j as %s', (text, expected) => {
    expect(gitignoreIgnoresWorktrees(text)).toBe(expected)
  })

  it('ignores the clone’s own exclude rules and the environment’s git configuration', () => {
    const before = process.env.GIT_CONFIG_COUNT
    process.env.GIT_CONFIG_COUNT = '1'
    process.env.GIT_CONFIG_KEY_0 = 'core.excludesFile'
    process.env.GIT_CONFIG_VALUE_0 = join(REPO, '.gitignore')
    try {
      expect(gitignoreIgnoresWorktrees('node_modules/\n')).toBe(false)
    } finally {
      if (before === undefined) {
        delete process.env.GIT_CONFIG_COUNT
      } else {
        process.env.GIT_CONFIG_COUNT = before
      }
      delete process.env.GIT_CONFIG_KEY_0
      delete process.env.GIT_CONFIG_VALUE_0
    }
  })
})

describe('findWorktreeLayoutProblems', () => {
  const healthy = {
    worktreesIgnored: true,
    rootPackageJsonText: JSON.stringify({
      name: 'root',
      scripts: { fleet: 'cd app && npm run fleet' },
    }),
    editorconfigText: '# top\nroot = true\n\n[*]\ncharset = utf-8\n',
  }

  it('accepts a hub that can hold nested trees', () => {
    expect(findWorktreeLayoutProblems(healthy)).toEqual([])
  })

  it('accepts the repository as it is', () => {
    expect(
      findWorktreeLayoutProblems({
        worktreesIgnored:
          gitignoreIgnoresWorktrees(readFileSync(join(REPO, '.gitignore'), 'utf8')) === true,
        rootPackageJsonText: readFileSync(join(REPO, 'package.json'), 'utf8'),
        editorconfigText: readFileSync(join(REPO, '.editorconfig'), 'utf8'),
      }),
    ).toEqual([])
  })

  it('refuses a hub whose .gitignore does not cover .claude/worktrees', () => {
    expect(findWorktreeLayoutProblems({ ...healthy, worktreesIgnored: false })).toEqual([
      expect.stringMatching(/^\.gitignore: must ignore \.claude\/worktrees\//),
    ])
  })

  // A nested tree whose own install is missing resolves packages from the hub's root node_modules — verified by
  // planting one — so the root package may declare nothing that folder could hold.
  it.each(['dependencies', 'devDependencies', 'optionalDependencies', 'peerDependencies'])(
    'refuses a root package.json with %s',
    (field) => {
      const text = JSON.stringify({ name: 'root', [field]: { yaml: '^2.0.0' } })
      expect(findWorktreeLayoutProblems({ ...healthy, rootPackageJsonText: text })).toEqual([
        expect.stringMatching(new RegExp(`^package\\.json: declares ${field};`)),
      ])
    },
  )

  it.each([
    ['missing', null],
    ['without root = true', '[*]\ncharset = utf-8\n'],
    ['with root = true only inside a section', '[*]\nroot = true\n'],
    ['with root = false', 'root = false\n[*]\n'],
  ])('refuses an .editorconfig %s', (_label, text) => {
    expect(findWorktreeLayoutProblems({ ...healthy, editorconfigText: text })).toEqual([
      expect.stringMatching(/^\.editorconfig: must set root = true/),
    ])
  })
})

// --- Against real repositories ---------------------------------------------------------------------------------

let root: string
let gitEnv: NodeJS.ProcessEnv

function git(cwd: string, ...args: string[]) {
  const result = spawnSync('git', ['-C', cwd, ...args], { env: gitEnv, encoding: 'utf8' })
  if (result.status !== 0) {
    throw new Error(`git ${args.join(' ')} failed: ${result.stderr}`)
  }
  return result.stdout.trim()
}

/** A fresh hub repository on main, with or without the ignore entry nested trees need. */
function makeHub(name: string, ignoresWorktrees: boolean) {
  const hub = join(root, name)
  mkdirSync(hub)
  git(hub, 'init', '--quiet', '--initial-branch=main')
  writeFileSync(
    join(hub, '.gitignore'),
    ignoresWorktrees ? 'node_modules/\n.claude/worktrees/\n' : 'node_modules/\n',
  )
  git(hub, 'add', '.')
  git(hub, 'commit', '--quiet', '-m', 'init')
  return hub
}

/** Runs the creation command from `cwd`, as `npm run worktree -- <argument>` does. */
function createWorktree(cwd: string, argument?: string) {
  return spawnSync(
    process.execPath,
    [join(SCRIPTS, 'new-worktree.mjs'), ...(argument ? [argument] : [])],
    {
      cwd,
      env: gitEnv,
      encoding: 'utf8',
    },
  )
}

beforeAll(() => {
  root = realpathSync.native(mkdtempSync(join(tmpdir(), 'sl-worktree-layout-')))
  const globalConfig = join(root, 'gitconfig')
  writeFileSync(globalConfig, '[user]\n\tname = Layout Suite\n\temail = suite@example.invalid\n')
  gitEnv = Object.fromEntries(
    Object.entries(process.env).filter(([key]) => !key.startsWith('GIT_')),
  )
  Object.assign(gitEnv, { GIT_CONFIG_GLOBAL: globalConfig, GIT_CONFIG_NOSYSTEM: '1' })
})

afterAll(() => {
  rmSync(root, { recursive: true, force: true })
})

describe('npm run worktree', () => {
  it('creates the tree in the hub, on its branch from main, and leaves the hub clean', () => {
    const hub = makeHub('hub-ok', true)
    const result = createWorktree(hub, 'feat/thing')
    expect(result.status, result.stderr).toBe(0)
    const tree = join(hub, '.claude', 'worktrees', 'feat-thing')
    expect(git(tree, 'rev-parse', '--abbrev-ref', 'HEAD')).toBe('feat/thing')
    expect(git(hub, 'status', '--porcelain')).toBe('')
    expect(result.stdout).toContain('EnterWorktree')
  })

  it('creates the tree in the hub when run from inside another worktree', () => {
    const hub = makeHub('hub-from-tree', true)
    expect(createWorktree(hub, 'feat/first').status).toBe(0)
    const first = join(hub, '.claude', 'worktrees', 'feat-first')
    const result = createWorktree(first, 'fix/second')
    expect(result.status, result.stderr).toBe(0)
    expect(existsSync(join(hub, '.claude', 'worktrees', 'fix-second'))).toBe(true)
    expect(existsSync(join(first, '.claude', 'worktrees'))).toBe(false)
  })

  it('refuses while the hub does not ignore .claude/worktrees, and creates nothing', () => {
    const hub = makeHub('hub-unignored', false)
    const result = createWorktree(hub, 'feat/thing')
    expect(result.status).toBe(1)
    expect(result.stderr).toMatch(/does not ignore \.claude\/worktrees\//)
    expect(existsSync(join(hub, '.claude', 'worktrees'))).toBe(false)
    expect(git(hub, 'branch', '--list', 'feat/thing')).toBe('')
  })

  it('refuses a malformed task, an existing branch and an existing folder', () => {
    const hub = makeHub('hub-refusals', true)
    expect(createWorktree(hub).stderr).toMatch(/expected <kind>\/<name>/)
    git(hub, 'branch', 'feat/taken')
    expect(createWorktree(hub, 'feat/taken').stderr).toMatch(/branch feat\/taken already exists/)
    mkdirSync(join(hub, '.claude', 'worktrees', 'feat-occupied'), { recursive: true })
    expect(createWorktree(hub, 'feat/occupied').stderr).toMatch(/already exists/)
  })

  it('refuses outside any repository', () => {
    const outside = join(root, 'plain')
    mkdirSync(outside)
    expect(createWorktree(outside, 'feat/thing').stderr).toMatch(
      /run this inside the SynapticLens hub/,
    )
  })
})

describe('isOtherCheckout', () => {
  it('recognises a nested worktree by its .git file, and a plain folder as part of the walk', () => {
    const hub = makeHub('hub-walk', true)
    expect(createWorktree(hub, 'inv/walk').status).toBe(0)
    expect(isOtherCheckout(join(hub, '.claude', 'worktrees', 'inv-walk'))).toBe(true)
    expect(isOtherCheckout(join(hub, '.claude'))).toBe(false)
    expect(isOtherCheckout(join(hub, '.claude', 'worktrees'))).toBe(false)
  })
})
