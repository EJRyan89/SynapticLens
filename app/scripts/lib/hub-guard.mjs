// The hub guard's judgement: whether one Claude Code tool call would edit the hub checkout, or move its HEAD or
// write its index or tree. The hook entry point (app/scripts/hub-guard.mjs) only reads stdin and prints; every
// decision is made here, so the regression suite can drive it against real temporary repositories.
//
// **Opt-in per clone, and inert otherwise.** Nothing is refused unless `git config synapticlens.hubGuard true`
// is set — a value in the shared `.git/config`, so it covers the hub and every worktree, and is never tracked.
// A cloud session and anyone else's clone are therefore never blocked by it.
//
// **It fails open.** Input it cannot judge is allowed with a note on stderr, because a hook that throws on an
// unforeseen command would otherwise block every tool in every session. That makes it a guard against the
// mistake that happens — a session committing or switching branch in the shared checkout — rather than a
// sandbox: shell redirection, another program writing a file, and git run inside a script all pass, and
// .claude/skills/orchestrate/SKILL.md says so.
//
// **Bash and PowerShell are read alike.** A Bash command is parsed here; a PowerShell command is parsed by
// PowerShell's own parser (hub-guard-powershell.ps1, started only for text that names git and a subcommand that
// writes), and both are walked to the same git invocations and judged by the same rules.
//
// Imports node's builtins only: the hook runs in checkouts that have no `node_modules`, which is the normal
// state of a new worktree.
import { spawnSync } from 'node:child_process'
import { existsSync, readFileSync, statSync } from 'node:fs'
import { homedir } from 'node:os'
import path from 'node:path'

/** The per-clone opt-in. Read with `--type=bool`, so `yes`, `on` and `1` count as well. */
const GUARD_SETTING = 'synapticlens.hubGuard'

/** The tools whose target is a single path. NotebookEdit names it `notebook_path`; the rest `file_path`. */
const FILE_TOOLS = new Set(['Edit', 'Write', 'MultiEdit', 'NotebookEdit'])

/** Git subcommands that move HEAD, or write the index or working tree, of the checkout they run in. */
const WRITING_SUBCOMMANDS = new Set([
  'add',
  'am',
  'apply',
  'checkout',
  'cherry-pick',
  'clean',
  'commit',
  'merge',
  'mv',
  'pull',
  'rebase',
  'reset',
  'restore',
  'revert',
  'rm',
  'stash',
  'switch',
])

/** The branch the hub holds, and the one name `switch` and `checkout` may still be given there. */
const MAIN = 'main'

const ADVICE =
  'The hub checkout stays on main and is never edited, so one session cannot commit, stash or switch away ' +
  "another session's uncommitted work. Create a task worktree with `npm run worktree -- <kind>/<name>` and " +
  'work there; `npm run fleet` lists the ones that exist. See .claude/skills/orchestrate/SKILL.md.'

// --- Paths ----------------------------------------------------------------------------------------------------

/**
 * A path as the shell spells it, as the platform does. On Windows, Git Bash writes `C:\x` as `/c/x` (and Cygwin
 * as `/cygdrive/c/x`); node would read either as a path on the current drive, which names nothing.
 */
export function fromShellPath(value, platform = process.platform) {
  if (platform !== 'win32') {
    return value
  }
  const drive = /^\/(?:cygdrive\/)?([A-Za-z])(?=\/|$)(.*)$/.exec(value)
  return drive ? `${drive[1].toUpperCase()}:${drive[2] || '/'}` : value
}

/** A path made absolute against `cwd`, after the shell spelling is undone. */
function resolvePath(value, cwd, platform = process.platform) {
  const native = fromShellPath(value, platform)
  const api = platform === 'win32' ? path.win32 : path.posix
  return api.resolve(fromShellPath(cwd, platform), native)
}

/** One spelling per location, so two paths git and the hook each produced can be compared. */
function samePath(left, right, platform = process.platform) {
  const canonical = (value) => {
    const forward = value.replaceAll('\\', '/').replace(/\/+$/, '')
    return platform === 'win32' ? forward.toLowerCase() : forward
  }
  return canonical(left) === canonical(right)
}

// --- Shell parsing --------------------------------------------------------------------------------------------

class ShellSyntaxError extends Error {}

/** Words that open or continue a compound command, and the wrappers that run the word after them. */
const PREFIX_WORDS = new Set([
  '!',
  '{',
  '}',
  'if',
  'then',
  'elif',
  'else',
  'while',
  'until',
  'do',
  'time',
  'exec',
  'command',
  'builtin',
  'nohup',
  'env',
])
const ASSIGNMENT = /^[A-Za-z_][A-Za-z0-9_]*=/
const NAME = /^[A-Za-z_][A-Za-z0-9_]*/

/**
 * Reads a shell command into a flat list of events: `{ kind: 'command', words }` for each simple command, and
 * `push` / `pop` around a subshell or command substitution, whose `cd` does not outlive it.
 *
 * A word is `{ text, dynamic }`; `dynamic` means it holds an expansion whose value the text does not settle —
 * a command substitution, an unset variable, arithmetic — so nothing should be concluded from it. Variables set
 * in the hook's own environment are expanded, since the hook inherits the session's.
 *
 * **Heredoc bodies are skipped as bodies**, the way the shell reads them, because a body is prose: an
 * apostrophe in a commit message would otherwise open a quote that never closes and swallow the command before
 * it. On a genuine syntax error the events read so far are still returned — bash runs each complete command
 * before it parses the next line, so those are commands that would have run.
 */
function parseShell(source, env = process.env) {
  const events = []
  const state = { source, index: 0, heredocs: [], env }
  try {
    parseList(state, events, null)
    return { events, error: null }
  } catch (error) {
    if (error instanceof ShellSyntaxError) {
      return { events, error: error.message }
    }
    throw error
  }
}

/** Parses commands until `closer` (`)` or a backtick) or the end of input. */
function parseList(state, events, closer) {
  let words = []
  let word = null
  const endWord = () => {
    if (word !== null) {
      words.push(word)
      word = null
    }
  }
  const endCommand = () => {
    endWord()
    if (words.length > 0) {
      events.push({ kind: 'command', words })
    }
    words = []
  }
  const append = (text, dynamic = false) => {
    word ??= { text: '', dynamic: false }
    word.text += text
    word.dynamic ||= dynamic
  }

  const { source } = state
  while (state.index < source.length) {
    const char = source[state.index]

    if (closer !== null && char === closer) {
      state.index++
      endCommand()
      return
    }

    if (char === '\n') {
      state.index++
      endCommand()
      skipHeredocBodies(state)
      continue
    }
    if (char === ' ' || char === '\t' || char === '\r') {
      state.index++
      endWord()
      continue
    }
    if (char === '#' && word === null) {
      while (state.index < source.length && source[state.index] !== '\n') {
        state.index++
      }
      continue
    }
    if (char === ';' || char === '|') {
      state.index++
      endCommand()
      continue
    }
    if (char === '&') {
      if (source[state.index + 1] === '>') {
        state.index++
        endWord()
        readRedirection(state)
        continue
      }
      state.index++
      endCommand()
      continue
    }
    if (char === '(' && word === null) {
      state.index++
      endCommand()
      events.push({ kind: 'push' })
      parseList(state, events, ')')
      events.push({ kind: 'pop' })
      continue
    }
    if (char === ')') {
      // Unbalanced, or a `case` pattern; either way it ends the command and changes no directory.
      state.index++
      endCommand()
      continue
    }
    if (char === '<' || char === '>') {
      if (source[state.index + 1] === '(') {
        // Process substitution: a command of its own, run in a subshell.
        state.index += 2
        events.push({ kind: 'push' })
        parseList(state, events, ')')
        events.push({ kind: 'pop' })
        append('', true)
        continue
      }
      // `2>file`: the digits were a file descriptor, not a word.
      if (word !== null && !word.dynamic && /^\d+$/.test(word.text)) {
        word = null
      }
      endWord()
      readRedirection(state)
      continue
    }
    if (char === '\\') {
      const next = source[state.index + 1]
      state.index += 2
      if (next !== undefined && next !== '\n') {
        append(next)
      }
      continue
    }
    if (char === "'") {
      append(readSingleQuoted(state))
      continue
    }
    if (char === '"') {
      readDoubleQuoted(state, events, append)
      continue
    }
    if (char === '`') {
      state.index++
      events.push({ kind: 'push' })
      parseList(state, events, '`')
      events.push({ kind: 'pop' })
      append('', true)
      continue
    }
    if (char === '$') {
      readDollar(state, events, append)
      continue
    }
    if (char === '~' && word === null) {
      const next = source[state.index + 1]
      if (next === undefined || next === '/' || /\s/.test(next)) {
        state.index++
        append(homedir().replaceAll('\\', '/'))
        continue
      }
    }

    append(char)
    state.index++
  }

  if (closer !== null) {
    throw new ShellSyntaxError(`unterminated ${closer === ')' ? '(' : closer}`)
  }
  endCommand()
}

/** A redirection operator and its target. The target is dropped; a heredoc's is remembered as its delimiter. */
function readRedirection(state) {
  const { source } = state
  const operator = /^(?:<<-|<<<|<<|<&|<>|&>>|&>|>>|>&|>\||<|>)/.exec(source.slice(state.index))[0]
  state.index += operator.length
  while (source[state.index] === ' ' || source[state.index] === '\t') {
    state.index++
  }
  const target = readBareWord(state)
  if (operator === '<<' || operator === '<<-') {
    if (target === '') {
      throw new ShellSyntaxError('heredoc without a delimiter')
    }
    state.heredocs.push({ delimiter: target, stripTabs: operator === '<<-' })
  }
}

/**
 * One word read for its literal text — a redirection target or heredoc delimiter, where the shell removes the
 * quotes and expands nothing that matters here.
 */
function readBareWord(state) {
  const { source } = state
  let text = ''
  while (state.index < source.length) {
    const char = source[state.index]
    if (/[\s;&|()<>]/.test(char)) {
      break
    }
    if (char === "'") {
      text += readSingleQuoted(state)
    } else if (char === '"') {
      state.index++
      while (state.index < source.length && source[state.index] !== '"') {
        if (source[state.index] === '\\') {
          state.index++
        }
        text += source[state.index] ?? ''
        state.index++
      }
      if (state.index >= source.length) {
        throw new ShellSyntaxError('unterminated "')
      }
      state.index++
    } else if (char === '\\') {
      text += source[state.index + 1] ?? ''
      state.index += 2
    } else {
      text += char
      state.index++
    }
  }
  return text
}

/** After a newline, each pending heredoc's body, up to and including its delimiter line. */
function skipHeredocBodies(state) {
  const { source } = state
  while (state.heredocs.length > 0) {
    const { delimiter, stripTabs } = state.heredocs.shift()
    while (state.index < source.length) {
      let end = source.indexOf('\n', state.index)
      if (end === -1) {
        end = source.length
      }
      let line = source.slice(state.index, end).replace(/\r$/, '')
      if (stripTabs) {
        line = line.replace(/^\t+/, '')
      }
      state.index = Math.min(end + 1, source.length)
      if (line === delimiter) {
        break
      }
    }
  }
}

function readSingleQuoted(state) {
  const { source } = state
  const end = source.indexOf("'", state.index + 1)
  if (end === -1) {
    throw new ShellSyntaxError("unterminated '")
  }
  const text = source.slice(state.index + 1, end)
  state.index = end + 1
  return text
}

function readDoubleQuoted(state, events, append) {
  const { source } = state
  state.index++
  append('')
  while (state.index < source.length) {
    const char = source[state.index]
    if (char === '"') {
      state.index++
      return
    }
    if (char === '\\') {
      const next = source[state.index + 1]
      state.index += 2
      if (next === '\n') {
        continue
      }
      append('$`"\\'.includes(next) ? next : `\\${next ?? ''}`)
      continue
    }
    if (char === '`') {
      state.index++
      events.push({ kind: 'push' })
      parseList(state, events, '`')
      events.push({ kind: 'pop' })
      append('', true)
      continue
    }
    if (char === '$') {
      readDollar(state, events, append)
      continue
    }
    append(char)
    state.index++
  }
  throw new ShellSyntaxError('unterminated "')
}

/** `$(…)`, `$((…))`, `${…}`, `$'…'`, `$NAME` and the special parameters, at `state.index`. */
function readDollar(state, events, append) {
  const { source } = state
  const rest = source.slice(state.index + 1)

  if (rest.startsWith('((')) {
    let depth = 0
    state.index++
    while (state.index < source.length) {
      const char = source[state.index++]
      if (char === '(') {
        depth++
      } else if (char === ')' && --depth === 0) {
        break
      }
    }
    append('', true)
    return
  }
  if (rest.startsWith('(')) {
    state.index += 2
    events.push({ kind: 'push' })
    parseList(state, events, ')')
    events.push({ kind: 'pop' })
    append('', true)
    return
  }
  if (rest.startsWith('{')) {
    const end = source.indexOf('}', state.index + 2)
    if (end === -1) {
      throw new ShellSyntaxError('unterminated ${')
    }
    const inner = source.slice(state.index + 2, end)
    state.index = end + 1
    appendVariable(state, append, NAME.exec(inner)?.[0] === inner ? inner : null)
    return
  }
  if (rest.startsWith("'")) {
    // ANSI-C quoting: a backslash escapes the next character, including a quote.
    let index = state.index + 2
    let text = ''
    while (index < source.length && source[index] !== "'") {
      if (source[index] === '\\') {
        index++
      }
      text += source[index] ?? ''
      index++
    }
    if (index >= source.length) {
      throw new ShellSyntaxError("unterminated $'")
    }
    state.index = index + 1
    append(text)
    return
  }
  const name = NAME.exec(rest)?.[0]
  if (name) {
    state.index += 1 + name.length
    appendVariable(state, append, name)
    return
  }
  if (/^[0-9@*#?$!-]/.test(rest)) {
    state.index += 2
    append('', true)
    return
  }
  state.index++
  append('$')
}

function appendVariable(state, append, name) {
  const value = name === null ? undefined : state.env[name]
  if (value === undefined) {
    append('', true)
  } else {
    append(value)
  }
}

// --- Git invocations ------------------------------------------------------------------------------------------

/**
 * Every git invocation a command makes, each with the directory it acts on — following `cd` and `pushd` across
 * `;`, `&&`, `||`, `|` and newlines, and `git -C` and `--work-tree` within one call. A directory of `null` means
 * the text does not settle it (`cd -`, `cd "$(…)"`, `--git-dir`), so the call cannot be judged.
 *
 * `bash -c`, `sh -c` and `eval` are read as the command they run. A script file is not, and is out of reach.
 */
export function gitInvocations(
  command,
  cwd,
  { env = process.env, platform = process.platform } = {},
) {
  const { events, error } = parseShell(command, env)
  const invocations = []
  const notes = error === null ? [] : [`stopped reading the command at a syntax error (${error})`]
  walkEvents(events, cwd, { env, platform }, invocations, notes, 0)
  return { invocations, notes }
}

/** The nesting `bash -c` and `eval` are followed to; deeper than this is a script, and out of reach. */
const MAX_DEPTH = 4

/**
 * `cwd` after moving to `target`: null when either is unknown, except that an absolute target settles it
 * whatever came before.
 */
function moveTo(cwd, target, platform) {
  if (target === undefined || target.dynamic) {
    return null
  }
  const api = platform === 'win32' ? path.win32 : path.posix
  if (cwd === null && !api.isAbsolute(fromShellPath(target.text, platform))) {
    return null
  }
  return resolvePath(target.text, cwd ?? api.sep, platform)
}

/**
 * Strips what runs *before* a command's name — assignments and the words that open or wrap a command — and
 * returns the rest, with any GIT_WORK_TREE or GIT_DIR an assignment set: a word for the first, null for the
 * second, whose working tree the text does not name.
 */
function commandProper(words) {
  let index = 0
  let workTree
  while (index < words.length) {
    const word = words[index]
    if (ASSIGNMENT.test(word.text)) {
      const name = word.text.slice(0, word.text.indexOf('='))
      if (name === 'GIT_WORK_TREE') {
        workTree = { text: word.text.slice(name.length + 1), dynamic: word.dynamic }
      } else if (name === 'GIT_DIR') {
        workTree = null
      }
    } else if (word.dynamic || !PREFIX_WORDS.has(word.text)) {
      break
    }
    index++
  }
  return { words: words.slice(index), workTree }
}

function walkEvents(events, startCwd, options, invocations, notes, depth) {
  const stack = []
  let cwd = startCwd
  for (const event of events) {
    if (event.kind === 'push') {
      stack.push(cwd)
      continue
    }
    if (event.kind === 'pop') {
      cwd = stack.length > 0 ? stack.pop() : cwd
      continue
    }

    const { words, workTree } = commandProper(event.words)
    if (words.length === 0) {
      continue
    }
    const [head, ...rest] = words
    const name = commandName(head)

    if (name === 'cd' || name === 'pushd') {
      const target = rest.find((word) => word.dynamic || !/^-[LPe@]+$/.test(word.text))
      cwd =
        target === undefined
          ? homedir()
          : target.text === '-'
            ? null
            : moveTo(cwd, target, options.platform)
    } else if (name === 'popd') {
      cwd = null
    } else if (name === 'eval') {
      followScript(name, rest, cwd, options, invocations, notes, depth, walkBashText)
    } else if (BASH_NAMES.has(name)) {
      followScript(name, bashScript(rest), cwd, options, invocations, notes, depth, walkBashText)
    } else if (POWERSHELL_NAMES.has(name)) {
      const script = powerShellScript(rest)
      followScript(name, script, cwd, options, invocations, notes, depth, walkPowerShellText)
    } else if (GIT_NAMES.has(name)) {
      const directory =
        workTree === undefined ? cwd : moveTo(cwd, workTree ?? undefined, options.platform)
      recordGitCall(rest, directory, options.platform, invocations, notes)
    }
  }
}

const BASH_NAMES = new Set(['bash', 'sh', 'zsh'])
const POWERSHELL_NAMES = new Set(['pwsh', 'pwsh.exe', 'powershell', 'powershell.exe'])
const GIT_NAMES = new Set(['git', 'git.exe'])

/** The name a command is called by, lower-cased and without its directory; null when it is computed. */
function commandName(word) {
  return word.dynamic ? null : path.posix.basename(word.text.replaceAll('\\', '/')).toLowerCase()
}

/** The script `bash -c` runs: the one word after `-c`. */
function bashScript(words) {
  return words[0]?.text === '-c' ? words.slice(1, 2) : []
}

/** The words after pwsh's `-Command` (which may be abbreviated to `-c`), every one of which it runs. */
function powerShellScript(words) {
  const index = words.findIndex(
    (word) => !word.dynamic && /^-c(?:o(?:m(?:m(?:a(?:n(?:d)?)?)?)?)?)?$/i.test(word.text),
  )
  return index === -1 ? [] : words.slice(index + 1)
}

/**
 * Follows a command another shell is handed as text — `bash -c`, `eval`, `pwsh -c` — by walking it from `cwd`.
 * It runs as a process (or, for eval, a parse) of its own, so a `cd` inside it does not reach the caller.
 */
function followScript(name, script, cwd, options, invocations, notes, depth, walkText) {
  if (script.length === 0) {
    return
  }
  if (script.some((word) => word.dynamic) || cwd === null || depth >= MAX_DEPTH) {
    notes.push(`could not read the command passed to ${name}`)
    return
  }
  walkText(script.map((word) => word.text).join(' '), cwd, options, invocations, notes, depth + 1)
}

function walkBashText(text, cwd, options, invocations, notes, depth) {
  walkEvents(parseShell(text, options.env).events, cwd, options, invocations, notes, depth)
}

/** Records one git call, or a note when its subcommand is computed at run time. */
function recordGitCall(words, directory, platform, invocations, notes) {
  const call = readGitCall(words, directory, platform)
  if (call === null) {
    notes.push('a git subcommand is computed at run time')
  } else if (call.subcommand !== null) {
    invocations.push(call)
  }
}

/** Options to git itself that take the next word as their value. */
const GIT_OPTIONS_WITH_VALUE = new Set(['-c', '--namespace', '--config-env', '--super-prefix'])

/**
 * git's own options and its subcommand: `{ directory, subcommand, arguments }`, with a null subcommand when there
 * is none to run (`git --version`), or null when the subcommand is computed at run time.
 */
function readGitCall(words, startDirectory, platform) {
  let directory = startDirectory
  let position = 0
  while (position < words.length) {
    const word = words[position]
    if (word.dynamic) {
      return null
    }
    const text = word.text
    if (!text.startsWith('-')) {
      return {
        directory,
        subcommand: text,
        arguments: words.slice(position + 1).map((rest) => rest.text),
      }
    }
    const inline = (option) =>
      text.startsWith(`${option}=`) ? { text: text.slice(option.length + 1), dynamic: false } : null
    if (text === '-C') {
      directory = moveTo(directory, words[position + 1], platform)
      position += 2
    } else if (text === '--work-tree' || inline('--work-tree')) {
      directory = moveTo(directory, inline('--work-tree') ?? words[position + 1], platform)
      position += inline('--work-tree') ? 1 : 2
    } else if (text === '--git-dir' || inline('--git-dir')) {
      directory = null
      position += inline('--git-dir') ? 1 : 2
    } else if (GIT_OPTIONS_WITH_VALUE.has(text)) {
      position += 2
    } else {
      position++
    }
  }
  return { directory, subcommand: null, arguments: [] }
}

/** Whether this git call would move HEAD or write the index or working tree of the checkout it runs in. */
export function writesCheckout({ subcommand, arguments: args }) {
  if (!WRITING_SUBCOMMANDS.has(subcommand)) {
    return false
  }
  if (subcommand === 'switch' || subcommand === 'checkout') {
    const named = args.filter((arg) => arg !== '-q' && arg !== '--quiet')
    return !(named.length === 1 && named[0] === MAIN)
  }
  if (subcommand === 'merge' || subcommand === 'pull') {
    return !args.includes('--ff-only')
  }
  if (subcommand === 'stash') {
    return args[0] !== 'list' && args[0] !== 'show'
  }
  if (subcommand === 'apply') {
    return !args.includes('--check')
  }
  return true
}

// --- PowerShell -----------------------------------------------------------------------------------------------

/**
 * Every git invocation a PowerShell command makes, each with the directory it acts on — the same result as
 * `gitInvocations`, read by PowerShell's own parser rather than a second hand-written grammar.
 *
 * **pwsh starts only for text that names git and a subcommand that writes**, because a process costs far more
 * than the git calls the guard makes, and text without both holds nothing it could refuse. A subcommand spelled
 * with escapes passes that filter unread, which is the line the guard already draws: the mistake that happens,
 * not a sandbox. Input pwsh cannot read, or a pwsh that cannot be started, is allowed with a note.
 */
export function powerShellInvocations(
  command,
  cwd,
  { env = process.env, platform = process.platform } = {},
) {
  const invocations = []
  const notes = []
  walkPowerShellText(command, cwd, { env, platform }, invocations, notes, 0)
  return { invocations, notes }
}

const NAMES_GIT = /git/i
const NAMES_WRITING_SUBCOMMAND = new RegExp(`\\b(?:${[...WRITING_SUBCOMMANDS].join('|')})\\b`, 'i')

/**
 * Only for a pwsh that hangs: reading is linear in the command, so this bounds a stuck process, not the work.
 * Generous, so a loaded machine cannot turn a refusal into an allowance, and inside the hook's own 30-second limit
 * with room for the git calls after it. When it fires, the call is allowed with a note.
 */
const POWERSHELL_TIMEOUT_MS = 20_000

/** The reader's source, read on first use so a Bash call never touches it. */
let powerShellReader = null

function walkPowerShellText(text, cwd, options, invocations, notes, depth) {
  if (!NAMES_GIT.test(text) || !NAMES_WRITING_SUBCOMMAND.test(text)) {
    return
  }
  const { events, note } = readPowerShell(text, options.env)
  if (note !== null) {
    notes.push(note)
    return
  }
  walkPowerShell(events, cwd, options, invocations, notes, depth)
}

/**
 * The reader's events for one command, or a note saying why there are none. Started with `-Command` rather than
 * `-File`, so no execution policy applies, and not with `-EncodedCommand`, which endpoint protection reads as a
 * sign of malware; the command itself travels base64-encoded on stdin, past any console code page.
 */
function readPowerShell(command, env) {
  powerShellReader ??= readFileSync(new URL('./hub-guard-powershell.ps1', import.meta.url), 'utf8')
  const result = spawnSync(
    'pwsh',
    ['-NoLogo', '-NoProfile', '-NonInteractive', '-Command', powerShellReader],
    {
      input: Buffer.from(command, 'utf8').toString('base64'),
      env,
      encoding: 'utf8',
      timeout: POWERSHELL_TIMEOUT_MS,
      windowsHide: true,
    },
  )
  if (result.error) {
    return {
      events: null,
      note: `could not start pwsh to read the command (${result.error.code ?? result.error.message})`,
    }
  }
  let output
  try {
    output = JSON.parse(result.stdout)
  } catch {
    return {
      events: null,
      note: `pwsh could not read the command (${result.stderr.trim().split(/\r?\n/)[0]})`,
    }
  }
  if (typeof output.error === 'string') {
    // PowerShell parses a whole script before it runs any of it, so a command that does not parse runs nothing —
    // unlike bash, whose complete commands before a syntax error have already run.
    return {
      events: null,
      note: `PowerShell would not run it, so nothing in it runs (${output.error})`,
    }
  }
  return { events: output.events, note: null }
}

const LOCATION_NAMES = new Set(['cd', 'chdir', 'sl', 'set-location'])
const PUSH_LOCATION_NAMES = new Set(['pushd', 'push-location'])
const POP_LOCATION_NAMES = new Set(['popd', 'pop-location'])

/** Whether `name`, without its dash, abbreviates `parameter` — PowerShell accepts any unambiguous prefix. */
const abbreviates = (name, parameter) => name.length > 0 && parameter.startsWith(name)

/**
 * The path a Set-Location or Push-Location call names: the `-Path` or `-LiteralPath` value, else the first
 * positional word. `undefined` when it names none; `null` when a path parameter has no value after it.
 */
function locationTarget(words) {
  for (let index = 0; index < words.length; index++) {
    const word = words[index]
    if (word.dynamic || !word.text.startsWith('-') || word.text === '-') {
      return word
    }
    const name = word.text.slice(1).toLowerCase()
    if (
      abbreviates(name, 'path') ||
      abbreviates(name, 'literalpath') ||
      ['pspath', 'lp'].includes(name)
    ) {
      return words[index + 1] ?? null
    }
    if (abbreviates(name, 'stackname')) {
      index++
    }
  }
  return undefined
}

/** Where a Set-Location to `target` leaves the session. `-` and `+` walk a history the text does not show. */
function locationAfter(cwd, target, platform) {
  if (target === undefined) {
    return homedir()
  }
  if (target === null || (!target.dynamic && (target.text === '-' || target.text === '+'))) {
    return null
  }
  // PowerShell's file system provider reads a leading ~ as the home directory; the parser leaves it as text.
  const home = !target.dynamic && /^~(?=$|[\\/])/.test(target.text)
  return moveTo(
    cwd,
    home ? { text: homedir() + target.text.slice(1), dynamic: false } : target,
    platform,
  )
}

/**
 * The PowerShell counterpart of `walkEvents`. A location is the session's, not a scope's — a script block's
 * Set-Location outlives the block — so only a child pwsh, which the reader brackets with push and pop, restores
 * one. Push-Location's stack is kept, and a pop past its bottom is unknown.
 */
function walkPowerShell(events, startCwd, options, invocations, notes, depth) {
  const parents = []
  let state = { cwd: startCwd, stack: [], gitEnvironmentSet: false }
  for (const event of events) {
    if (event.kind === 'push') {
      parents.push(state)
      state = { ...state, stack: [] }
      continue
    }
    if (event.kind === 'pop') {
      state = parents.pop() ?? state
      continue
    }
    if (event.kind === 'gitEnv') {
      state.gitEnvironmentSet = true
      continue
    }
    if (event.kind === 'note') {
      notes.push(event.text)
      continue
    }

    const [head, ...rest] = event.words
    const name = commandName(head)
    if (LOCATION_NAMES.has(name)) {
      state.cwd = locationAfter(state.cwd, locationTarget(rest), options.platform)
    } else if (PUSH_LOCATION_NAMES.has(name)) {
      const target = locationTarget(rest)
      state.stack.push(state.cwd)
      if (target !== undefined) {
        state.cwd = locationAfter(state.cwd, target, options.platform)
      }
    } else if (POP_LOCATION_NAMES.has(name)) {
      state.cwd = state.stack.length > 0 ? state.stack.pop() : null
    } else if (BASH_NAMES.has(name)) {
      followScript(
        name,
        bashScript(rest),
        state.cwd,
        options,
        invocations,
        notes,
        depth,
        walkBashText,
      )
    } else if (GIT_NAMES.has(name)) {
      const directory = state.gitEnvironmentSet ? null : state.cwd
      recordGitCall(rest, directory, options.platform, invocations, notes)
    }
  }
}

// --- Repository queries ---------------------------------------------------------------------------------------

/** Runs git in `cwd`, never throwing: a hook must not die on a directory git refuses. */
function runGit(cwd, args) {
  const result = spawnSync('git', ['-C', cwd, ...args], { encoding: 'utf8', windowsHide: true })
  return { code: result.status ?? -1, stdout: result.stdout ?? '', stderr: result.stderr ?? '' }
}

/** The nearest directory at or above `target` that exists, and the path from it down to `target`. */
function nearestExisting(target) {
  let directory = target
  const below = []
  for (;;) {
    if (existsSync(directory) && statSync(directory).isDirectory()) {
      return { directory, below: below.reverse() }
    }
    const parent = path.dirname(directory)
    if (parent === directory) {
      return null
    }
    below.push(path.basename(directory))
    directory = parent
  }
}

/**
 * The repository queries the guard needs, answered by git. Injected into `decide` so the cases that need no
 * repository can be tested without one; the regression suite runs these against real worktrees.
 */
export const gitRepository = {
  /** `{ toplevel, hub, isHub }` for the checkout holding `directory`, or null outside a non-bare repository. */
  checkoutOf(directory) {
    const found = nearestExisting(directory)
    if (found === null) {
      return null
    }
    const result = runGit(found.directory, [
      'rev-parse',
      '--path-format=absolute',
      '--show-toplevel',
      '--git-common-dir',
    ])
    const [toplevel, common] = result.stdout.split(/\r?\n/)
    if (result.code !== 0 || !toplevel || !common) {
      return null
    }
    // The main worktree is the parent of the common git directory — unless the repository keeps its git
    // directory elsewhere, when git's own list names it first.
    let hub = path.posix.basename(common) === '.git' ? path.posix.dirname(common) : null
    if (hub === null) {
      const list = runGit(found.directory, ['worktree', 'list', '--porcelain']).stdout.split(
        /\r?\n/,
      )
      const bare = list.includes('bare')
      hub = bare ? null : (list[0]?.replace(/^worktree /, '') ?? null)
    }
    return hub === null ? null : { toplevel, hub, isHub: samePath(toplevel, hub) }
  },

  /** Whether this clone opted in. `undefined` with a note when the value is set but is not a boolean. */
  guardEnabled(directory, notes) {
    const found = nearestExisting(directory)
    if (found === null) {
      return false
    }
    const result = runGit(found.directory, ['config', '--type=bool', '--get', GUARD_SETTING])
    if (result.code > 1) {
      notes.push(`${GUARD_SETTING} could not be read as a boolean (${result.stderr.trim()})`)
      return false
    }
    return result.stdout.trim() === 'true'
  },

  /** Whether the hub's ignore rules cover `target`, tracked or not; null when git cannot say. */
  isIgnored(target) {
    const found = nearestExisting(target)
    if (found === null) {
      return null
    }
    const relative = found.below.length > 0 ? found.below.join('/') : '.'
    const { code } = runGit(found.directory, ['check-ignore', '-q', '--no-index', '--', relative])
    return code === 0 ? true : code === 1 ? false : null
  },
}

// --- The decision ---------------------------------------------------------------------------------------------

/**
 * The verdict on one PreToolUse event: `{ deny: string | null, notes: string[] }`. `deny` is the reason shown to
 * the session; `notes` are what the guard could not judge and allowed anyway.
 */
export function decide(
  event,
  { repository = gitRepository, env = process.env, platform = process.platform } = {},
) {
  const notes = []
  if (env.CLAUDE_CODE_REMOTE === 'true') {
    return { deny: null, notes }
  }
  if (event === null || typeof event !== 'object') {
    return { deny: null, notes: ['the hook input is not a JSON object'] }
  }
  const tool = event.tool_name
  const input = event.tool_input ?? {}
  const cwd = typeof event.cwd === 'string' && event.cwd !== '' ? event.cwd : process.cwd()

  if (FILE_TOOLS.has(tool)) {
    const target = input.file_path ?? input.notebook_path
    if (typeof target !== 'string' || target === '') {
      return { deny: null, notes: [`${tool} named no path`] }
    }
    const absolute = resolvePath(target, cwd, platform)
    if (!repository.guardEnabled(absolute, notes)) {
      return { deny: null, notes }
    }
    const checkout = repository.checkoutOf(absolute)
    if (checkout === null || !checkout.isHub) {
      return { deny: null, notes }
    }
    const ignored = repository.isIgnored(absolute)
    if (ignored === null) {
      notes.push(`could not tell whether ${absolute} is ignored`)
      return { deny: null, notes }
    }
    if (ignored) {
      return { deny: null, notes }
    }
    return {
      deny: `Hub guard: ${tool} would change ${absolute}, a tracked path in the hub checkout ${checkout.hub}. ${ADVICE}`,
      notes,
    }
  }

  const readShell = SHELL_TOOLS.get(tool)
  if (readShell !== undefined) {
    const command = input.command
    if (typeof command !== 'string') {
      return { deny: null, notes: [`${tool} named no command`] }
    }
    return judgeInvocations(readShell(command, cwd, { env, platform }), repository)
  }

  return { deny: null, notes }
}

/** The tools that run a shell command, and how each one's command is read into git invocations. */
const SHELL_TOOLS = new Map([
  ['Bash', gitInvocations],
  ['PowerShell', powerShellInvocations],
])

/** Refuses the first invocation that would change a guarded hub checkout; the rest of the verdict is notes. */
function judgeInvocations(found, repository) {
  const notes = [...found.notes]
  for (const call of found.invocations) {
    if (!writesCheckout(call)) {
      continue
    }
    if (call.directory === null) {
      notes.push(`could not tell where \`git ${call.subcommand}\` runs`)
      continue
    }
    if (!repository.guardEnabled(call.directory, notes)) {
      continue
    }
    const checkout = repository.checkoutOf(call.directory)
    if (checkout !== null && checkout.isHub) {
      const shown = ['git', call.subcommand, ...call.arguments].join(' ')
      return {
        deny: `Hub guard: \`${shown}\` would change the hub checkout ${checkout.hub}. ${ADVICE}`,
        notes,
      }
    }
  }
  return { deny: null, notes }
}
