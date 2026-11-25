// @vitest-environment node
import { spawnSync } from 'node:child_process'
import { mkdirSync, mkdtempSync, realpathSync, rmSync, writeFileSync } from 'node:fs'
import { homedir, tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { afterAll, beforeAll, describe, expect, it } from 'vitest'
import {
  decide,
  fromShellPath,
  gitInvocations,
  powerShellInvocations,
  writesCheckout,
  type Repository,
} from '../../scripts/lib/hub-guard.mjs'

// The hub guard refuses edits to the hub checkout and git commands that would move its HEAD or write its index
// or tree. Its two failure directions cost differently: a guard that refuses too much blocks every session in
// the clone, and one that refuses too little is the prose rule it replaced. So the suite pins both, and runs the
// hook as Claude Code does — a process reading JSON on stdin — against real repositories with a real worktree
// nested under .claude/worktrees, because "which checkout is this path in" is exactly the question a nested tree
// makes hard and a fake repository would answer for free.

const HOOK = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'scripts', 'hub-guard.mjs')

// --- Reading commands -----------------------------------------------------------------------------------------

/** The git calls a command makes, as `subcommand@directory` — the two facts the guard decides on. */
const calls = (command: string, cwd = '/hub', env: Record<string, string | undefined> = {}) =>
  gitInvocations(command, cwd, { platform: 'linux', env }).invocations.map(
    (call) => `${call.subcommand}@${call.directory}`,
  )

describe('gitInvocations', () => {
  it('follows cd across ; && || | and newlines', () => {
    expect(calls('cd /tree; git commit')).toEqual(['commit@/tree'])
    expect(calls('cd /tree && git commit')).toEqual(['commit@/tree'])
    expect(calls('false || cd /tree || git commit')).toEqual(['commit@/tree'])
    expect(calls('cd /tree | git commit')).toEqual(['commit@/tree'])
    expect(calls('cd /tree\ngit commit')).toEqual(['commit@/tree'])
    expect(calls('cd tree && git add . && cd .. && git commit')).toEqual([
      'add@/hub/tree',
      'commit@/hub',
    ])
  })

  it('applies git -C relative to the directory the shell is in, and cumulatively', () => {
    expect(calls('git -C /tree commit')).toEqual(['commit@/tree'])
    expect(calls('cd /tree && git -C ../hub commit')).toEqual(['commit@/hub'])
    expect(calls('git -C a -C b status')).toEqual(['status@/hub/a/b'])
    expect(calls('git --work-tree=/tree add x')).toEqual(['add@/tree'])
  })

  it('scopes a subshell or command substitution’s cd to it', () => {
    expect(calls('(cd /tree && git commit); git commit')).toEqual(['commit@/tree', 'commit@/hub'])
    expect(calls('echo $(cd /tree; git rev-parse HEAD); git commit')).toEqual([
      'rev-parse@/tree',
      'commit@/hub',
    ])
  })

  it('sees git behind assignments, wrappers and compound-command keywords', () => {
    expect(calls('GIT_EDITOR=true git commit')).toEqual(['commit@/hub'])
    expect(calls('if true; then git commit; fi')).toEqual(['commit@/hub'])
    expect(calls('{ git commit; }')).toEqual(['commit@/hub'])
    expect(calls('/usr/bin/git -c user.name=x commit')).toEqual(['commit@/hub'])
    expect(calls("bash -c 'cd /tree && git commit'")).toEqual(['commit@/tree'])
  })

  it('does not mistake quoted text or a comment for a command', () => {
    expect(calls('echo "git commit; git reset --hard"')).toEqual([])
    expect(calls("echo 'git commit' # git reset --hard")).toEqual([])
  })

  // The trap the hook was specified around: an apostrophe in a heredoc body is prose, and reading it as a quote
  // would swallow everything before it — including the commit that the body is the message of.
  it('reads a heredoc body as a body, so its quotes cannot hide the command before it', () => {
    const command = "git commit -F - <<'EOF'\nIt's done, and \"that\" is that\nEOF\ngit status"
    expect(calls(command)).toEqual(['commit@/hub', 'status@/hub'])
    const substitution = 'git commit -m "$(cat <<\'EOF\'\nDon\'t "quote" me\nEOF\n)"'
    expect(calls(substitution)).toEqual(['commit@/hub'])
    expect(calls("cat <<-END\n\tit's\n\tEND\ngit commit")).toEqual(['commit@/hub'])
  })

  it('still judges the commands before a syntax error, and says it stopped', () => {
    const found = gitInvocations('git commit -m wip\necho "unterminated', '/hub', {
      platform: 'linux',
    })
    expect(found.invocations.map((call) => call.subcommand)).toEqual(['commit'])
    expect(found.notes.join()).toMatch(/syntax error/)
  })

  it('marks a directory the text does not settle as unknown rather than guessing', () => {
    expect(calls('cd "$(mktemp -d)" && git commit')).toEqual(['commit@null'])
    expect(calls('cd - && git commit')).toEqual(['commit@null'])
    expect(calls('cd $NOWHERE_SET && git commit')).toEqual(['commit@null'])
    expect(calls('cd - && cd /tree && git commit')).toEqual(['commit@/tree'])
  })

  it('expands a variable the session has set', () => {
    expect(calls('cd "$TREE" && git commit', '/hub', { TREE: '/tree' })).toEqual(['commit@/tree'])
  })

  it('understands Git Bash drive paths on Windows', () => {
    expect(fromShellPath('/c/Users/x', 'win32')).toBe('C:/Users/x')
    expect(fromShellPath('/cygdrive/d/x', 'win32')).toBe('D:/x')
    expect(fromShellPath('/c/Users/x', 'linux')).toBe('/c/Users/x')
    const found = gitInvocations('cd /c/work/tree && git commit', 'C:\\hub', { platform: 'win32' })
    expect(found.invocations[0].directory).toBe('C:\\work\\tree')
  })

  it('reads the command handed to pwsh -c as PowerShell, in a process of its own', () => {
    expect(
      calls(
        "powershell -NoProfile -Command 'cd /tree; git commit'; git add x",
        '/hub',
        process.env,
      ),
    ).toEqual(['commit@/tree', 'add@/hub'])
  })
})

// --- Reading PowerShell commands ------------------------------------------------------------------------------

// These start a real pwsh, as the hook does: the guard reads PowerShell with PowerShell's own parser, and a double
// standing in for it would test only that the double agrees with the walker.

/** The same as `calls`, for a PowerShell command; the session's environment is kept so pwsh can be found. */
const psCalls = (command: string, cwd = '/hub', env: Record<string, string | undefined> = {}) =>
  powerShellInvocations(command, cwd, {
    platform: 'linux',
    env: { ...process.env, ...env },
  }).invocations.map((call) => `${call.subcommand}@${call.directory}`)

const psNotes = (command: string, env: Record<string, string | undefined> = process.env) =>
  powerShellInvocations(command, '/hub', { platform: 'linux', env }).notes.join()

/**
 * The session's environment with PATH naming only a directory that does not exist, so pwsh cannot be found.
 * Removing PATH is not enough: with none in the child's environment, Windows searches the parent's.
 */
const withoutPath = () => ({
  ...Object.fromEntries(
    Object.entries(process.env).filter(([key]) => key.toUpperCase() !== 'PATH'),
  ),
  PATH: join(tmpdir(), 'sl-hub-guard-no-such-directory'),
})

// Each case below reads several forms in one command, because each command is one pwsh start and the reader
// reports every git call a command makes — so one start proves as much as five would.
describe('powerShellInvocations', () => {
  it('follows cd, Set-Location, sl and chdir across ; && || | and newlines', () => {
    const command = [
      'cd /a; git commit',
      'Set-Location -Path /b && git commit',
      'sl -LiteralPath:/c || git commit',
      'chdir /d | git commit',
      'cd e',
      'git add .',
      'cd ..',
      'git commit',
    ].join('\n')
    expect(psCalls(command)).toEqual([
      'commit@/a',
      'commit@/b',
      'commit@/c',
      'commit@/d',
      'add@/d/e',
      'commit@/d',
    ])
  })

  it('applies git -C and --work-tree, and sees git and Set-Location by any name they are called by', () => {
    const command = [
      'git -C /tree commit',
      'cd /tree; git -C ../hub add x',
      'git --work-tree=/w add y',
      '& git.exe rm z',
      "& 'C:/Program Files/Git/cmd/git.exe' mv a b",
      'Microsoft.PowerShell.Management\\Set-Location /m; git revert c',
    ].join('\n')
    expect(psCalls(command)).toEqual([
      'commit@/tree',
      'add@/hub',
      'add@/w',
      'rm@/tree',
      'mv@/tree',
      'revert@/m',
    ])
  })

  it('keeps Push-Location’s stack, reads a bare cd as home, and marks what it cannot see as unknown', () => {
    const command = [
      'Push-Location /tree; git commit; Pop-Location; git commit',
      'popd; git add x', // past the bottom of the stack
      'cd /a; cd; git rm y', // a bare cd goes home
      'cd -; git mv a b', // a history the text does not show
    ].join('\n')
    expect(psCalls(command)).toEqual([
      'commit@/tree',
      'commit@/hub',
      'add@null',
      `rm@${homedir()}`,
      'mv@null',
    ])
    const tilde = powerShellInvocations('cd ~/x; git commit', '/hub', {
      platform: process.platform,
      env: process.env,
    })
    expect(tilde.invocations[0].directory).toBe(join(homedir(), 'x'))
  })

  // The same trap the Bash reading was specified around, in PowerShell's spelling: a quote inside a here-string
  // is prose, and must not hide the command after it — nor may quoted text or a comment read as a command.
  it('reads here-strings, quoted text and comments as text', () => {
    const command = [
      "git commit -m @'",
      'It\'s "quoted"',
      "'@",
      "Write-Output 'git reset --hard; git rm x' # git reset --hard",
      '<# git clean -fd #> git status',
    ].join('\n')
    expect(psCalls(command)).toEqual(['commit@/hub', 'status@/hub'])
  })

  it('reads nothing from a command PowerShell would refuse to run, and says so', () => {
    const found = powerShellInvocations('git commit -m x\nWrite-Output "unterminated', '/hub', {
      platform: 'linux',
      env: process.env,
    })
    expect(found.invocations).toEqual([])
    expect(found.notes.join()).toMatch(/PowerShell would not run it/)
  })

  it('expands a variable the session has set, and marks anything else computed as unknown', () => {
    const command = [
      'git $verb commit',
      'cd (Get-Random); git add x',
      'cd $env:SL_HUB_GUARD_UNSET; git rm y',
      'cd $env:SL_HUB_GUARD_TREE; git mv a b',
      'cd "$env:SL_HUB_GUARD_TREE/sub"; git revert c',
      '$env:GIT_DIR = "x"; git commit',
    ].join('\n')
    const found = powerShellInvocations(command, '/hub', {
      platform: 'linux',
      env: { ...process.env, SL_HUB_GUARD_TREE: '/tree' },
    })
    expect(found.invocations.map((call) => `${call.subcommand}@${call.directory}`)).toEqual([
      'add@null',
      'rm@null',
      'mv@/tree',
      'revert@/tree/sub',
      'commit@null',
    ])
    expect(found.notes.join()).toMatch(/a git subcommand is computed at run time/)
  })

  it('reads iex in this session, and pwsh -c and bash -c each in a process of its own', () => {
    const command = [
      "iex 'cd /tree'; git commit",
      "pwsh -c 'cd /p; git add x'; git rm y",
      "bash -c 'cd /b && git mv a b'",
      "$env:GIT_WORK_TREE = '/w'; git revert c",
    ].join('\n')
    expect(psCalls(command)).toEqual(['commit@/tree', 'add@/p', 'rm@/tree', 'mv@/b', 'revert@null'])
  })

  it('resolves Windows paths', () => {
    const found = powerShellInvocations(
      'cd C:\\work\\tree; git commit; git -C D:/x add y',
      'C:\\hub',
      { platform: 'win32', env: process.env },
    )
    expect(found.invocations.map((call) => call.directory)).toEqual(['C:\\work\\tree', 'D:\\x'])
  })

  // Starting pwsh costs a process, so it starts only when the text names git and a subcommand that writes. With
  // no pwsh to find, a command that passes that filter says so; one that does not never tried.
  it('starts pwsh only for a command that could write a checkout, and allows with a note when it cannot', () => {
    expect(psNotes('git status; git log --oneline; Get-ChildItem', withoutPath())).toBe('')
    const unread = powerShellInvocations('git commit -m x', '/hub', {
      platform: 'linux',
      env: withoutPath(),
    })
    expect(unread.invocations).toEqual([])
    expect(unread.notes.join()).toMatch(/could not start pwsh/)
  })
})

// --- Which git calls change a checkout ------------------------------------------------------------------------

const writes = (command: string) => {
  const [call] = gitInvocations(`git ${command}`, '/hub', { platform: 'linux' }).invocations
  return writesCheckout(call)
}

describe('writesCheckout', () => {
  it.each([
    'add .',
    'am patch.mbox',
    'apply fix.patch',
    'checkout feat/x',
    'checkout -- file',
    'checkout main -- file',
    'cherry-pick abc123',
    'clean -fd',
    'commit -m x',
    'merge feat/x',
    'mv a b',
    'pull',
    'rebase main',
    'reset --hard',
    'restore file',
    'revert abc123',
    'rm file',
    'stash',
    'stash push -m x',
    'stash pop',
    'switch feat/x',
    'switch -c new',
  ])('refuses `git %s`', (command) => {
    expect(writes(command)).toBe(true)
  })

  it.each([
    'switch main',
    'checkout main',
    'switch -q main',
    'merge --ff-only origin/main',
    'pull --ff-only',
    'stash list',
    'stash show -p',
    'apply --check fix.patch',
    'fetch',
    'status',
    'log --oneline',
    'worktree add .claude/worktrees/feat-x -b feat/x main',
    'branch -d feat/x',
    'push origin feat/x',
  ])('allows `git %s`', (command) => {
    expect(writes(command)).toBe(false)
  })
})

// --- Decisions that need no repository ------------------------------------------------------------------------

/** A repository double that answers "this is the guarded hub" to everything, so only `decide` is under test. */
const everythingIsTheHub: Repository = {
  checkoutOf: () => ({ toplevel: '/hub', hub: '/hub', isHub: true }),
  guardEnabled: () => true,
  isIgnored: () => false,
}
const local = { CLAUDE_CODE_REMOTE: '' }

describe('decide', () => {
  it('refuses nothing in a cloud session', () => {
    const event = { tool_name: 'Write', tool_input: { file_path: '/hub/x' }, cwd: '/hub' }
    expect(
      decide(event, { repository: everythingIsTheHub, env: { CLAUDE_CODE_REMOTE: 'true' } }).deny,
    ).toBeNull()
    expect(
      decide(event, { repository: everythingIsTheHub, env: local, platform: 'linux' }).deny,
    ).not.toBeNull()
  })

  it('allows input it cannot judge, and says why', () => {
    expect(decide(null, { repository: everythingIsTheHub, env: local })).toMatchObject({
      deny: null,
    })
    expect(
      decide({ tool_name: 'Edit', tool_input: {} }, { repository: everythingIsTheHub, env: local })
        .notes,
    ).toEqual(['Edit named no path'])
    expect(
      decide({ tool_name: 'Bash', tool_input: {} }, { repository: everythingIsTheHub, env: local })
        .deny,
    ).toBeNull()
    const unknown = decide(
      { tool_name: 'Bash', tool_input: { command: 'cd "$(pick)" && git commit' }, cwd: '/hub' },
      { repository: everythingIsTheHub, env: local, platform: 'linux' },
    )
    expect(unknown.deny).toBeNull()
    expect(unknown.notes.join()).toMatch(/could not tell where `git commit` runs/)
  })

  it('names both ways forward in the reason', () => {
    const { deny } = decide(
      { tool_name: 'Bash', tool_input: { command: 'git switch feat/x' }, cwd: '/hub' },
      { repository: everythingIsTheHub, env: local, platform: 'linux' },
    )
    expect(deny).toContain('npm run worktree -- <kind>/<name>')
    expect(deny).toContain('npm run fleet')
  })

  it('judges a PowerShell command as it judges a Bash one', () => {
    const judge = (command: string) =>
      decide(
        { tool_name: 'PowerShell', tool_input: { command }, cwd: '/hub' },
        {
          repository: everythingIsTheHub,
          env: { ...process.env, ...local },
          platform: 'linux',
        },
      )
    expect(judge('git switch feat/x').deny).toContain('`git switch feat/x` would change the hub')
    expect(judge('git switch main').deny).toBeNull()
    expect(judge('Get-ChildItem').deny).toBeNull()
    expect(
      decide(
        { tool_name: 'PowerShell', tool_input: {} },
        { repository: everythingIsTheHub, env: local },
      ).notes,
    ).toEqual(['PowerShell named no command'])
  })
})

// --- The hook, against real repositories ----------------------------------------------------------------------

let root: string
let hub: string
let tree: string
let outside: string
let gitEnv: NodeJS.ProcessEnv

/** git in `cwd` under the suite's isolated configuration, failing the test on a non-zero exit. */
function git(cwd: string, ...args: string[]) {
  const result = spawnSync('git', ['-C', cwd, ...args], { env: gitEnv, encoding: 'utf8' })
  if (result.status !== 0) {
    throw new Error(`git ${args.join(' ')} failed: ${result.stderr}`)
  }
  return result.stdout.trim()
}

/** Runs the hook as Claude Code does, returning the refusal reason (or null) and what it wrote to stderr. */
function hook(input: string | object, env: NodeJS.ProcessEnv = {}) {
  const result = spawnSync(process.execPath, [HOOK], {
    input: typeof input === 'string' ? input : JSON.stringify(input),
    env: { ...gitEnv, ...env },
    encoding: 'utf8',
  })
  expect(result.status).toBe(0)
  const stdout = result.stdout.trim()
  const reason =
    stdout === '' ? null : JSON.parse(stdout).hookSpecificOutput.permissionDecisionReason
  return { reason: reason as string | null, stderr: result.stderr }
}

const edit = (filePath: string, cwd = hub) =>
  hook({ tool_name: 'Edit', tool_input: { file_path: filePath }, cwd })
const bash = (command: string, cwd = hub) =>
  hook({ tool_name: 'Bash', tool_input: { command }, cwd })
const powershell = (command: string, cwd = hub) =>
  hook({ tool_name: 'PowerShell', tool_input: { command }, cwd })

beforeAll(() => {
  root = realpathSync.native(mkdtempSync(join(tmpdir(), 'sl-hub-guard-')))
  hub = join(root, 'hub')
  outside = join(root, 'not-a-repo')
  mkdirSync(hub)
  mkdirSync(outside)
  // Nothing from the developer's own git configuration may reach the repositories under test — an inherited
  // `synapticlens.hubGuard`, or the GIT_CONFIG_COUNT injection that exercises the real hub, would make the
  // "inert" cases pass or fail for reasons of the machine.
  const globalConfig = join(root, 'gitconfig')
  writeFileSync(globalConfig, '[user]\n\tname = Hub Guard Suite\n\temail = suite@example.invalid\n')
  gitEnv = Object.fromEntries(
    Object.entries(process.env).filter(([key]) => !key.startsWith('GIT_')),
  )
  Object.assign(gitEnv, {
    GIT_CONFIG_GLOBAL: globalConfig,
    GIT_CONFIG_NOSYSTEM: '1',
    CLAUDE_CODE_REMOTE: '',
  })

  git(hub, 'init', '--quiet', '--initial-branch=main')
  writeFileSync(join(hub, '.gitignore'), '.claude/worktrees/\n*.local.json\n')
  writeFileSync(join(hub, 'README.md'), 'hub\n')
  git(hub, 'add', '.')
  git(hub, 'commit', '--quiet', '-m', 'init')
  git(
    hub,
    'worktree',
    'add',
    '--quiet',
    join('.claude', 'worktrees', 'feat-x'),
    '-b',
    'feat/x',
    'main',
  )
  tree = join(hub, '.claude', 'worktrees', 'feat-x')
  git(hub, 'config', 'synapticlens.hubGuard', 'true')
})

afterAll(() => {
  rmSync(root, { recursive: true, force: true })
})

describe('the hook, with the guard enabled', () => {
  it('refuses an edit to a tracked path in the hub, and to a new one', () => {
    expect(edit(join(hub, 'README.md')).reason).toMatch(/tracked path in the hub checkout/)
    expect(edit(join(hub, 'src', 'new', 'File.cs')).reason).not.toBeNull()
  })

  it('allows an edit in the nested worktree, which is its own checkout', () => {
    expect(edit(join(tree, 'README.md'), tree).reason).toBeNull()
    expect(edit(join(tree, 'src', 'new.ts'), tree).reason).toBeNull()
  })

  it('refuses a worktree session writing into the hub by absolute path', () => {
    expect(edit(join(hub, 'README.md'), tree).reason).not.toBeNull()
  })

  it('allows an ignored path in the hub, so local settings and build output stay writable', () => {
    expect(edit(join(hub, '.claude', 'settings.local.json')).reason).toBeNull()
  })

  it('reads NotebookEdit’s notebook_path', () => {
    const { reason } = hook({
      tool_name: 'NotebookEdit',
      tool_input: { notebook_path: join(hub, 'n.ipynb') },
      cwd: hub,
    })
    expect(reason).not.toBeNull()
  })

  it('refuses git that moves the hub’s HEAD or writes its tree, and allows the rest', () => {
    expect(bash('git switch feat/x').reason).toMatch(
      /`git switch feat\/x` would change the hub checkout/,
    )
    expect(bash('git commit -m x').reason).not.toBeNull()
    expect(bash('git stash').reason).not.toBeNull()
    expect(bash('git fetch').reason).toBeNull()
    expect(bash('git switch main').reason).toBeNull()
    expect(bash('git pull --ff-only').reason).toBeNull()
    expect(bash('git status && git log --oneline').reason).toBeNull()
  })

  it('lets the hub act on a worktree, and stops a worktree session reaching into the hub', () => {
    expect(bash(`cd "${tree}" && git commit -m x`).reason).toBeNull()
    expect(bash(`git -C "${tree}" switch -c other`).reason).toBeNull()
    expect(bash('cd ../../.. && git reset --hard', tree).reason).not.toBeNull()
    expect(bash(`git -C "${hub}" commit -m x`, tree).reason).not.toBeNull()
    expect(bash('git commit -m x', tree).reason).toBeNull()
  })

  // Each PowerShell call here starts node and then pwsh, so these prove the wiring against real repositories and
  // leave the reading itself to the powerShellInvocations cases above.
  it('refuses the same git through PowerShell, and allows the same rest', () => {
    expect(powershell('git switch feat/x').reason).toMatch(
      /`git switch feat\/x` would change the hub checkout/,
    )
    expect(powershell('git fetch; git status; git log --oneline').reason).toBeNull()
  })

  it('lets the hub act on a worktree through PowerShell, and stops a worktree reaching into the hub', () => {
    expect(powershell(`Set-Location '${tree}'; git commit -m x`).reason).toBeNull()
    expect(powershell(`git -C '${hub}' commit -m x`, tree).reason).not.toBeNull()
  })

  it('is not fooled by a heredoc with unbalanced quotes', () => {
    expect(bash("git commit -F - <<'EOF'\nIt's the hub\nEOF").reason).not.toBeNull()
  })

  it('allows a command from a directory that is no repository', () => {
    expect(bash('git commit -m x', outside).reason).toBeNull()
    expect(edit(join(outside, 'x.txt'), outside).reason).toBeNull()
  })

  it('allows, with a note, input that is not JSON', () => {
    const { reason, stderr } = hook('{ not json')
    expect(reason).toBeNull()
    expect(stderr).toMatch(/hub guard: the hook failed and allowed the call/)
  })

  it('refuses nothing in a cloud session', () => {
    expect(
      hook(
        { tool_name: 'Edit', tool_input: { file_path: join(hub, 'README.md') }, cwd: hub },
        { CLAUDE_CODE_REMOTE: 'true' },
      ).reason,
    ).toBeNull()
  })
})

describe('the hook, with the guard not enabled', () => {
  it.each([
    ['unset', null],
    ['false', 'false'],
  ])('refuses nothing when the setting is %s', (_label, value) => {
    if (value === null) {
      git(hub, 'config', '--unset', 'synapticlens.hubGuard')
    } else {
      git(hub, 'config', 'synapticlens.hubGuard', value)
    }
    try {
      expect(edit(join(hub, 'README.md')).reason).toBeNull()
      expect(bash('git switch feat/x').reason).toBeNull()
      expect(powershell('git switch feat/x').reason).toBeNull()
    } finally {
      git(hub, 'config', 'synapticlens.hubGuard', 'true')
    }
  })

  it('honours the setting injected through the environment, as the real hub is exercised', () => {
    git(hub, 'config', '--unset', 'synapticlens.hubGuard')
    try {
      const injected = {
        GIT_CONFIG_COUNT: '1',
        GIT_CONFIG_KEY_0: 'synapticlens.hubGuard',
        GIT_CONFIG_VALUE_0: 'true',
      }
      expect(
        hook(
          { tool_name: 'Bash', tool_input: { command: 'git switch feat/x' }, cwd: hub },
          injected,
        ).reason,
      ).not.toBeNull()
    } finally {
      git(hub, 'config', 'synapticlens.hubGuard', 'true')
    }
  })
})
