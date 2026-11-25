// Keeps Claude Code the instruction source of truth while letting Codex load all of the same guidance and
// discover the same skills, by validating the project-instruction limits and thin pointers rather than
// duplicated workflow bodies. The same shape holds for environments: one setup script, and a one-line wrapper
// per runtime that is checked for calling it.
//
// Pure: every filesystem fact arrives as data, so the rules can be tested without a fixture tree — the same
// arrangement as gate-inventory.mjs. That matters more here than usual, because the frontmatter reader has to
// cope with folded scalars and quoted scalars, and a parser that silently returns the wrong string would make
// this gate pass while the two sides disagreed.

import { parseDocument } from 'yaml'

/**
 * Codex's built-in ceiling on a project instruction document, in bytes.
 *
 * Written here rather than read from the config, because the config is the thing being checked against it: a
 * value derived from `.codex/config.toml` would agree with whatever that file said.
 *
 * **Deliberately not exported.** A test importing it would assert the constant against itself; the suite
 * writes `32768` as its own literal instead, which is what makes the assertion mean anything. knip catches
 * the export if it is ever added back.
 */
const CODEX_DEFAULT_PROJECT_DOC_MAX_BYTES = 32_768

/** Where the canonical skills live, relative to an adapter directory. */
const canonicalPointerFor = (name) => `../../../.claude/skills/${name}/SKILL.md`
const resourcePointerFor = (name) => `../../../.claude/skills/${name}/`

/**
 * The only body an adapter may carry. Written as a literal rather than derived from path arithmetic: deriving
 * it from the same calculation the adapter uses would let a wrong layout agree with itself.
 */
export function expectedAdapterBody(name) {
  return (
    `Read and follow \`${canonicalPointerFor(name)}\` as the authoritative workflow.\n` +
    `Resolve all relative paths and supporting resources from \`${resourcePointerFor(name)}\`.`
  )
}

/**
 * Reads `name`, `description`, the frontmatter keys and the body out of a SKILL.md.
 * Returns `{ metadata, errors }`; `metadata` is undefined when the frontmatter is unusable.
 */
export function parseSkillFrontmatter(content) {
  const lines = content.replaceAll('\r\n', '\n').split('\n')
  if (lines[0] !== '---') {
    return { metadata: undefined, errors: ['missing opening YAML frontmatter delimiter'] }
  }

  const closing = lines.indexOf('---', 1)
  if (closing < 0) {
    return { metadata: undefined, errors: ['missing closing YAML frontmatter delimiter'] }
  }

  const document = parseDocument(lines.slice(1, closing).join('\n'), { uniqueKeys: true })
  if (document.errors.length > 0) {
    return {
      metadata: undefined,
      errors: document.errors.map((error) => `invalid YAML frontmatter: ${error.message}`),
    }
  }

  const fields = document.toJS()
  if (fields === null || typeof fields !== 'object' || Array.isArray(fields)) {
    return { metadata: undefined, errors: ['YAML frontmatter must be a mapping'] }
  }

  const errors = []
  const name = fields.name
  const description = fields.description
  if (typeof name !== 'string' || name.length === 0) {
    errors.push('name must be a non-empty string')
  }
  if (typeof description !== 'string' || description.length === 0) {
    errors.push('description must be a non-empty string')
  } else if (description.length > 1024) {
    errors.push(`description is ${description.length} characters; Codex allows at most 1024`)
  }

  return {
    metadata: {
      name,
      description,
      keys: Object.keys(fields),
      body: lines
        .slice(closing + 1)
        .join('\n')
        .trim(),
    },
    errors,
  }
}

/** The one script every agent runtime's environment wrapper runs. */
const AGENT_SETUP_SCRIPT = 'scripts/agent-setup.sh'
const CLAUDE_SETTINGS_PATH = '.claude/settings.json'
const COPILOT_SETUP_PATH = '.github/workflows/copilot-setup-steps.yml'

/** Copilot runs this job and ignores every other job in the file. */
const COPILOT_SETUP_JOB = 'copilot-setup-steps'

/**
 * Whether Claude Code's settings run the setup script from a SessionStart hook, as a failure message or null.
 *
 * The event matters as much as the command: the same script hooked to another event runs, just never at the
 * moment a session is provisioned.
 */
function claudeWrapperProblem(settingsText) {
  if (settingsText === null || settingsText === undefined) {
    return `missing, so a Claude Code cloud session never runs ${AGENT_SETUP_SCRIPT}`
  }

  let settings
  try {
    settings = JSON.parse(settingsText)
  } catch (error) {
    return `not valid JSON: ${error.message}`
  }

  const sessionStart = settings?.hooks?.SessionStart
  const commands = (Array.isArray(sessionStart) ? sessionStart : [])
    .flatMap((entry) => (Array.isArray(entry?.hooks) ? entry.hooks : []))
    .map((hook) => hook?.command)
    .filter((command) => typeof command === 'string')
  return commands.some((command) => command.includes(AGENT_SETUP_SCRIPT))
    ? null
    : `no SessionStart hook runs ${AGENT_SETUP_SCRIPT}`
}

/**
 * Every attribution line Claude Code's settings leave turned on, as failure messages.
 *
 * The repository carries no AI-attribution lines, and settings are the only way to stop Claude Code writing its
 * own. They have to be the *project's*: a cloud session starts in a fresh container that never sees anyone's
 * user-level settings, and neither does a contributor's machine. Each value is held separately because each one
 * alone puts a line back — the commit trailer, the pull request line, and the session link a cloud session adds
 * to its commits, which is included whenever `sessionUrl` is anything but `false`.
 *
 * Settings that are missing or not JSON yield nothing here: `claudeWrapperProblem` already reports them, and one
 * defect gets one message.
 */
function claudeAttributionProblems(settingsText) {
  let settings
  try {
    settings = JSON.parse(settingsText ?? '')
  } catch {
    return []
  }

  const attribution = settings?.attribution ?? {}
  const problems = []
  if (attribution.commit !== '') {
    problems.push('attribution.commit must be "" so commits carry no attribution trailer')
  }
  if (attribution.pr !== '') {
    problems.push('attribution.pr must be "" so pull requests carry no attribution line')
  }
  if (attribution.sessionUrl !== false) {
    problems.push('attribution.sessionUrl must be false so cloud commits carry no session link')
  }
  return problems
}

/** The hub guard's hook: the tools it judges, and the script that judges them. */
const HUB_GUARD_MATCHER = 'Edit|Write|MultiEdit|NotebookEdit|Bash|PowerShell'
const HUB_GUARD_SCRIPT = 'app/scripts/hub-guard.mjs'

/**
 * Whether Claude Code's settings run the hub guard on every tool that can edit a file or run git, as a failure
 * message or null. The matcher is held whole: a tool dropped from it is a way to edit the hub that nothing
 * refuses, and nothing about a session would show it. Settings that are missing or not JSON yield nothing here,
 * for the same reason as the attribution check.
 */
function hubGuardProblem(settingsText) {
  let settings
  try {
    settings = JSON.parse(settingsText ?? '')
  } catch {
    return null
  }
  const preToolUse = settings?.hooks?.PreToolUse
  const registered = (Array.isArray(preToolUse) ? preToolUse : []).some(
    (entry) =>
      entry?.matcher === HUB_GUARD_MATCHER &&
      (Array.isArray(entry?.hooks) ? entry.hooks : []).some(
        (hook) => typeof hook?.command === 'string' && hook.command.includes(HUB_GUARD_SCRIPT),
      ),
  )
  return registered
    ? null
    : `no PreToolUse hook with matcher "${HUB_GUARD_MATCHER}" runs ${HUB_GUARD_SCRIPT}`
}

/**
 * What the tracked settings decide that is a developer's to decide, as failure messages.
 *
 * **What a developer allows Claude Code to do is that developer's**, so it lives in their user or local settings
 * and never in a file every clone receives — a `permissions` block here would grant or deny on everyone's behalf,
 * and a committed `settings.local.json` is one developer's choices handed to every other. The tracked file keeps
 * what has to be the same for everyone: the attribution switches, the setup hook, the hub guard.
 */
function settingsOwnershipProblems(settingsText, trackedFiles) {
  const problems = []
  try {
    const settings = JSON.parse(settingsText ?? '')
    if (settings !== null && typeof settings === 'object' && 'permissions' in settings) {
      problems.push({
        path: CLAUDE_SETTINGS_PATH,
        message:
          'holds "permissions"; what a developer allows belongs in their user or local settings',
      })
    }
  } catch {
    // Missing or not JSON: claudeWrapperProblem reports it.
  }
  for (const file of trackedFiles) {
    if (file.split('/').pop() === 'settings.local.json') {
      problems.push({
        path: file,
        message: 'is committed; local settings are one developer’s and stay untracked',
      })
    }
  }
  return problems
}

/**
 * Whether Copilot's setup workflow runs the setup script from its one recognised job, as a failure message or
 * null. Read as YAML rather than searched as text, so a comment naming the script is not mistaken for a step
 * running it.
 */
function copilotWrapperProblem(workflowText) {
  if (workflowText === null || workflowText === undefined) {
    return `missing, so a Copilot session never runs ${AGENT_SETUP_SCRIPT}`
  }

  const document = parseDocument(workflowText)
  if (document.errors.length > 0) {
    return `invalid YAML: ${document.errors[0].message}`
  }

  const job = document.toJS()?.jobs?.[COPILOT_SETUP_JOB]
  if (job === undefined || job === null) {
    return `has no ${COPILOT_SETUP_JOB} job, the only one Copilot runs`
  }

  const steps = Array.isArray(job.steps) ? job.steps : []
  return steps.some(
    (step) => typeof step?.run === 'string' && step.run.includes(AGENT_SETUP_SCRIPT),
  )
    ? null
    : `no step of the ${COPILOT_SETUP_JOB} job runs ${AGENT_SETUP_SCRIPT}`
}

/** Reads the two top-level settings this deliberately minimal project config may contain. */
function parseCodexConfig(configText) {
  const errors = []
  const settings = new Map()
  for (const line of configText.replaceAll('\r\n', '\n').split('\n')) {
    const trimmed = line.trim()
    if (trimmed.length === 0 || trimmed.startsWith('#')) {
      continue
    }

    if (trimmed.startsWith('[')) {
      errors.push('must contain only top-level fallback and instruction-size settings')
      continue
    }

    const assignment = /^([a-z_]+)\s*=\s*(.+)$/.exec(trimmed)
    if (!assignment) {
      errors.push(`unrecognized configuration line: ${trimmed}`)
      continue
    }

    const [, key, value] = assignment
    if (settings.has(key)) {
      errors.push(`duplicate ${key} setting`)
      continue
    }
    if (key !== 'project_doc_fallback_filenames' && key !== 'project_doc_max_bytes') {
      errors.push(`unsupported project setting ${key}`)
      continue
    }
    settings.set(key, value)
  }

  const fallback = settings.get('project_doc_fallback_filenames')
  const maxBytesText = settings.get('project_doc_max_bytes')
  const maxBytes = /^\d+$/.test(maxBytesText ?? '') ? Number(maxBytesText) : undefined
  if (maxBytesText !== undefined && (!Number.isSafeInteger(maxBytes) || maxBytes <= 0)) {
    errors.push('project_doc_max_bytes must be a positive integer')
  }

  return {
    namesClaudeFallback: /^\[\s*["']CLAUDE\.md["']\s*\]$/.test(fallback ?? ''),
    maxBytes,
    errors,
  }
}

/** True when the Codex config names CLAUDE.md as the project instruction fallback. */
export function configNamesClaudeFallback(configText) {
  const config = parseCodexConfig(configText)
  return config.errors.length === 0 && config.namesClaudeFallback
}

/**
 * Every disagreement between the canonical Claude skills and their Codex adapters, as `path: message` strings.
 *
 * `configText` is null when the file could not be read. `canonicalGuidanceBytes` is the on-disk size of
 * CLAUDE.md, and `rootInstructionFiles` names higher-precedence files that would shadow the fallback.
 * `adapterRootEntries` describes what sits directly under `.agents/skills`, so a stray file or symlink there is
 * caught rather than ignored. `skills` carries the pair of documents for each name, plus the adapter directory's
 * contents. `rootGuidanceText` is CLAUDE.md itself and `nestedGuidanceFiles` the repo-relative paths of every
 * other CLAUDE.md on disk, which together decide whether the directory-guidance table is complete.
 * `claudeSettingsText` and `copilotSetupText` are the two tracked environment wrappers, each null when absent.
 * `trackedFiles` is every path a clone holds, which is where a committed local settings file would show.
 */
export function findAiConfigDrift({
  configText,
  canonicalGuidanceBytes,
  rootInstructionFiles,
  canonicalNames,
  adapterRootEntries,
  skills,
  rootGuidanceText = '',
  nestedGuidanceFiles = [],
  claudeSettingsText,
  copilotSetupText,
  trackedFiles = [],
}) {
  const failures = []
  const fail = (path, message) => failures.push(`${path}: ${message}`)

  // **Every runtime provisions its cloud environment from the same tracked script.** Each one looks for setup in
  // a different place, so each gets a wrapper; a wrapper that stops calling the script provisions nothing and
  // reports nothing — the session starts without pwsh or the SDK and concludes the checks cannot run. Codex
  // keeps its wrapper in its own web settings, out of reach of any gate, which is why only these two are read.
  const claudeProblem = claudeWrapperProblem(claudeSettingsText)
  if (claudeProblem !== null) {
    fail(CLAUDE_SETTINGS_PATH, claudeProblem)
  }
  for (const problem of claudeAttributionProblems(claudeSettingsText)) {
    fail(CLAUDE_SETTINGS_PATH, problem)
  }
  const guardProblem = hubGuardProblem(claudeSettingsText)
  if (guardProblem !== null) {
    fail(CLAUDE_SETTINGS_PATH, guardProblem)
  }
  for (const { path, message } of settingsOwnershipProblems(claudeSettingsText, trackedFiles)) {
    fail(path, message)
  }
  const copilotProblem = copilotWrapperProblem(copilotSetupText)
  if (copilotProblem !== null) {
    fail(COPILOT_SETUP_PATH, copilotProblem)
  }

  if (configText === null || configText === undefined) {
    fail('.codex/config.toml', 'missing or unreadable Codex project configuration')
  } else {
    const config = parseCodexConfig(configText)
    for (const error of config.errors) {
      fail('.codex/config.toml', error)
    }
    if (!config.namesClaudeFallback) {
      fail('.codex/config.toml', 'must configure CLAUDE.md as the project instruction fallback')
    }
    if (config.maxBytes === undefined) {
      fail('.codex/config.toml', 'must configure project_doc_max_bytes')
    } else if (config.maxBytes < canonicalGuidanceBytes) {
      fail(
        '.codex/config.toml',
        `project_doc_max_bytes must be at least ${canonicalGuidanceBytes} to load CLAUDE.md completely`,
      )
    } else if (config.maxBytes > CODEX_DEFAULT_PROJECT_DOC_MAX_BYTES) {
      // **Raising the limit is the tempting fix and the wrong one.** It works only for a Codex that loaded
      // this file; one that did not falls back to the default and silently reads a truncated document. Held
      // to the default, the configured value is belt-and-braces rather than the thing making it work. Room
      // comes from a nested CLAUDE.md named in the root's table, which is why that is gated too.
      fail(
        '.codex/config.toml',
        `project_doc_max_bytes may not exceed Codex's ${CODEX_DEFAULT_PROJECT_DOC_MAX_BYTES}-byte default — move a section into a nested CLAUDE.md instead of raising it`,
      )
    }
  }

  for (const file of rootInstructionFiles) {
    fail(file, 'takes precedence over the configured CLAUDE.md fallback')
  }

  // **A nested CLAUDE.md is invisible to Codex, which loads one project doc.** Claude Code picks one up
  // automatically on touching its tree; Codex never does, so the root has to name it or the two runtimes are
  // reading different instructions with every gate green. Asserted by **equality**, not by "every file on disk
  // is listed": the reverse direction catches a table entry left behind after its file moved, which reads as
  // guidance a session is expected to have and cannot open.
  const listedPaths = new Set(
    [...rootGuidanceText.matchAll(/`([^`\s]+\/CLAUDE\.md)`/g)].map((match) => match[1]),
  )
  for (const path of [...nestedGuidanceFiles].sort()) {
    if (!listedPaths.has(path)) {
      fail(path, 'missing from the directory-guidance table in CLAUDE.md, so Codex never loads it')
    }
  }
  const onDisk = new Set(nestedGuidanceFiles)
  for (const path of [...listedPaths].sort()) {
    if (!onDisk.has(path)) {
      fail('CLAUDE.md', `directory-guidance table names ${path}, which does not exist`)
    }
  }

  for (const entry of adapterRootEntries) {
    if (!entry.isDirectory || entry.isSymbolicLink) {
      fail(
        `.agents/skills/${entry.name}`,
        'adapter root may contain only regular per-skill directories',
      )
    }
  }

  const adapterNames = new Set(
    adapterRootEntries.filter((entry) => entry.isDirectory).map((entry) => entry.name),
  )
  const canonical = [...canonicalNames].sort()
  for (const name of canonical) {
    if (!adapterNames.has(name)) {
      fail(`.claude/skills/${name}/SKILL.md`, `missing .agents/skills/${name}/SKILL.md adapter`)
    }
  }
  for (const name of [...adapterNames].sort()) {
    if (!canonicalNames.includes(name)) {
      fail(`.agents/skills/${name}/SKILL.md`, 'adapter has no canonical Claude skill')
    }
  }

  for (const name of canonical) {
    if (!adapterNames.has(name)) {
      continue
    }

    const pair = skills[name]
    const canonicalPath = `.claude/skills/${name}/SKILL.md`
    const adapterPath = `.agents/skills/${name}/SKILL.md`
    const parsedCanonical = parseSkillFrontmatter(pair.canonicalText)
    const parsedAdapter = parseSkillFrontmatter(pair.adapterText)
    for (const error of parsedCanonical.errors) {
      fail(canonicalPath, error)
    }
    for (const error of parsedAdapter.errors) {
      fail(adapterPath, error)
    }
    if (!parsedCanonical.metadata || !parsedAdapter.metadata) {
      continue
    }

    const source = parsedCanonical.metadata
    const adapter = parsedAdapter.metadata
    if (source.name !== name) {
      fail(canonicalPath, `name ${source.name} does not match directory ${name}`)
    }
    if (adapter.name !== source.name) {
      fail(adapterPath, 'name must exactly match the canonical skill')
    }
    if (adapter.description !== source.description) {
      fail(adapterPath, 'description must exactly match the canonical skill')
    }

    const unexpected = adapter.keys.filter((key) => key !== 'name' && key !== 'description')
    if (unexpected.length > 0) {
      fail(
        adapterPath,
        `adapter frontmatter may contain only name and description, found ${unexpected.join(', ')}`,
      )
    }

    if (
      pair.adapterChildren.length !== 1 ||
      pair.adapterChildren[0] !== 'SKILL.md' ||
      pair.adapterFileIsSymbolicLink
    ) {
      fail(
        `.agents/skills/${name}`,
        'adapter must contain one regular SKILL.md file and no copied resources',
      )
    }

    if (adapter.body !== expectedAdapterBody(name)) {
      fail(adapterPath, 'body must contain only the canonical workflow and resource pointers')
    }
  }

  return failures
}
