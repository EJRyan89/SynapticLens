import { describe, it, expect } from 'vitest'
import {
  configNamesClaudeFallback,
  expectedAdapterBody,
  findAiConfigDrift,
  parseSkillFrontmatter,
} from '../../scripts/lib/ai-config.mjs'

// The drift this guards is a Codex adapter that stops matching the Claude skill it points at — a description
// reworded on one side, a skill added with no counterpart, or an adapter quietly growing a body of its own.
// None of those break a build, so nothing else would notice.

const CANONICAL = `---
name: local-ci
description: >-
  Run the checks locally. Use this when asked to "run CI",
  or before proposing a commit.
---

The real workflow, with several paragraphs and a code block.
`

const adapter = (name: string, description: string) =>
  `---\nname: ${name}\ndescription: ${description}\n---\n\n${expectedAdapterBody(name)}\n`

// Mutable mirror of AiConfigInput: the shipped type is readonly, and every case below works by taking the
// in-sync fixture and breaking exactly one thing about it.
interface MutableInput {
  configText: string | null
  canonicalGuidanceBytes: number
  rootInstructionFiles: string[]
  canonicalNames: string[]
  adapterRootEntries: { name: string; isDirectory: boolean; isSymbolicLink: boolean }[]
  skills: Record<
    string,
    {
      canonicalText: string
      adapterText: string
      adapterChildren: string[]
      adapterFileIsSymbolicLink: boolean
    }
  >
  rootGuidanceText: string
  nestedGuidanceFiles: string[]
  claudeSettingsText: string | null
  copilotSetupText: string | null
  trackedFiles?: string[]
}

const CLAUDE_SETTINGS = JSON.stringify({
  attribution: { commit: '', pr: '', sessionUrl: false },
  hooks: {
    SessionStart: [
      {
        hooks: [
          {
            type: 'command',
            command:
              '[ "$CLAUDE_CODE_REMOTE" = "true" ] && bash "$CLAUDE_PROJECT_DIR/scripts/agent-setup.sh" || true',
          },
        ],
      },
    ],
    PreToolUse: [
      {
        matcher: 'Edit|Write|MultiEdit|NotebookEdit|Bash|PowerShell',
        hooks: [
          { type: 'command', command: 'node "$CLAUDE_PROJECT_DIR/app/scripts/hub-guard.mjs"' },
        ],
      },
    ],
  },
})

const COPILOT_SETUP = `name: Copilot Setup Steps
on:
  workflow_dispatch: {}
permissions:
  contents: read
jobs:
  copilot-setup-steps:
    runs-on: ubuntu-latest
    timeout-minutes: 30
    steps:
      - uses: actions/checkout@v7
      - run: bash scripts/agent-setup.sh
`

/** The happy path: one skill, one adapter, both agreeing. */
const inSync = (): MutableInput => ({
  configText: 'project_doc_fallback_filenames = ["CLAUDE.md"]\nproject_doc_max_bytes = 32768\n',
  canonicalGuidanceBytes: 29_147,
  rootInstructionFiles: [],
  canonicalNames: ['local-ci'],
  adapterRootEntries: [{ name: 'local-ci', isDirectory: true, isSymbolicLink: false }],
  skills: {
    'local-ci': {
      canonicalText: CANONICAL,
      adapterText: adapter(
        'local-ci',
        '>-\n  Run the checks locally. Use this when asked to "run CI",\n  or before proposing a commit.',
      ),
      adapterChildren: ['SKILL.md'],
      adapterFileIsSymbolicLink: false,
    },
  },
  rootGuidanceText: 'See [`app/src/CLAUDE.md`](app/src/CLAUDE.md) for the renderer.\n',
  nestedGuidanceFiles: ['app/src/CLAUDE.md'],
  claudeSettingsText: CLAUDE_SETTINGS,
  copilotSetupText: COPILOT_SETUP,
})

describe('parseSkillFrontmatter', () => {
  it('folds a >- scalar into one space-joined line', () => {
    const { metadata, errors } = parseSkillFrontmatter(CANONICAL)
    expect(errors).toEqual([])
    expect(metadata?.name).toBe('local-ci')
    expect(metadata?.description).toBe(
      'Run the checks locally. Use this when asked to "run CI", or before proposing a commit.',
    )
    expect(metadata?.body).toBe('The real workflow, with several paragraphs and a code block.')
  })

  it('decodes a quoted scalar rather than keeping its quotes', () => {
    const { metadata } = parseSkillFrontmatter(
      '---\nname: "a"\ndescription: "b: c"\n---\n\nBody.\n',
    )
    expect(metadata?.name).toBe('a')
    expect(metadata?.description).toBe('b: c')
  })

  it('reports a missing or unterminated frontmatter block', () => {
    expect(parseSkillFrontmatter('no frontmatter').errors).toContain(
      'missing opening YAML frontmatter delimiter',
    )
    expect(parseSkillFrontmatter('---\nname: a\n').errors).toContain(
      'missing closing YAML frontmatter delimiter',
    )
  })

  it('reports a duplicate key rather than silently taking one of them', () => {
    const { errors } = parseSkillFrontmatter('---\nname: a\nname: b\ndescription: d\n---\n\nB.\n')
    expect(errors).not.toEqual([])
  })

  it('reports a duplicate key written with valid YAML whitespace', () => {
    const { errors } = parseSkillFrontmatter('---\nname: a\nname : b\ndescription: d\n---\n\nB.\n')
    expect(errors).not.toEqual([])
  })

  it('holds the description to Codex’s 1024-character limit', () => {
    const long = 'x'.repeat(1025)
    const { errors } = parseSkillFrontmatter(`---\nname: a\ndescription: ${long}\n---\n\nB.\n`)
    expect(errors).toContain('description is 1025 characters; Codex allows at most 1024')
  })

  it('handles CRLF, which a Windows checkout produces', () => {
    const { metadata, errors } = parseSkillFrontmatter(
      '---\r\nname: a\r\ndescription: d\r\n---\r\n\r\nBody.\r\n',
    )
    expect(errors).toEqual([])
    expect(metadata?.description).toBe('d')
  })
})

describe('configNamesClaudeFallback', () => {
  it('accepts either quote style', () => {
    expect(configNamesClaudeFallback('project_doc_fallback_filenames = ["CLAUDE.md"]')).toBe(true)
    expect(configNamesClaudeFallback("project_doc_fallback_filenames = ['CLAUDE.md']")).toBe(true)
  })

  it('rejects a config that points somewhere else, or nowhere', () => {
    expect(configNamesClaudeFallback('project_doc_fallback_filenames = ["AGENTS.md"]')).toBe(false)
    expect(configNamesClaudeFallback('# nothing here')).toBe(false)
  })

  it('rejects a fallback assignment scoped under a TOML table', () => {
    expect(
      configNamesClaudeFallback('[features]\nproject_doc_fallback_filenames = ["CLAUDE.md"]\n'),
    ).toBe(false)
  })
})

describe('findAiConfigDrift', () => {
  it('passes when the adapter mirrors the skill', () => {
    expect(findAiConfigDrift(inSync())).toEqual([])
  })

  it('catches a description reworded on one side', () => {
    const input = inSync()
    input.skills['local-ci'].adapterText = adapter('local-ci', 'Something else entirely.')
    expect(findAiConfigDrift(input)).toContain(
      '.agents/skills/local-ci/SKILL.md: description must exactly match the canonical skill',
    )
  })

  it('catches a skill added on either side alone', () => {
    const missingAdapter = inSync()
    missingAdapter.canonicalNames = ['local-ci', 'new-skill']
    expect(findAiConfigDrift(missingAdapter)).toContain(
      '.claude/skills/new-skill/SKILL.md: missing .agents/skills/new-skill/SKILL.md adapter',
    )

    const orphanAdapter = inSync()
    orphanAdapter.adapterRootEntries.push({
      name: 'ghost',
      isDirectory: true,
      isSymbolicLink: false,
    })
    expect(findAiConfigDrift(orphanAdapter)).toContain(
      '.agents/skills/ghost/SKILL.md: adapter has no canonical Claude skill',
    )
  })

  it('catches an adapter that grew a body of its own', () => {
    const input = inSync()
    input.skills['local-ci'].adapterText =
      `---\nname: local-ci\ndescription: >-\n  Run the checks locally. Use this when asked to "run CI",\n  or before proposing a commit.\n---\n\nA copied workflow.\n`
    expect(findAiConfigDrift(input)).toContain(
      '.agents/skills/local-ci/SKILL.md: body must contain only the canonical workflow and resource pointers',
    )
  })

  it('catches copied resources beside the adapter, and a symlinked adapter', () => {
    const withResource = inSync()
    withResource.skills['local-ci'].adapterChildren = ['SKILL.md', 'reference.md']
    expect(findAiConfigDrift(withResource)).toContain(
      '.agents/skills/local-ci: adapter must contain one regular SKILL.md file and no copied resources',
    )

    const symlinked = inSync()
    symlinked.skills['local-ci'].adapterFileIsSymbolicLink = true
    expect(findAiConfigDrift(symlinked)).toContain(
      '.agents/skills/local-ci: adapter must contain one regular SKILL.md file and no copied resources',
    )
  })

  it('catches a stray file or symlink directly under the adapter root', () => {
    const strayFile = inSync()
    strayFile.adapterRootEntries.push({
      name: 'README.md',
      isDirectory: false,
      isSymbolicLink: false,
    })
    expect(findAiConfigDrift(strayFile)).toContain(
      '.agents/skills/README.md: adapter root may contain only regular per-skill directories',
    )
  })

  it('catches extra frontmatter keys, which would make the adapter behave differently', () => {
    const input = inSync()
    input.skills['local-ci'].adapterText =
      `---\nname: local-ci\ndescription: >-\n  Run the checks locally. Use this when asked to "run CI",\n  or before proposing a commit.\nmodel: opus\n---\n\n${expectedAdapterBody('local-ci')}\n`
    expect(findAiConfigDrift(input)).toContain(
      '.agents/skills/local-ci/SKILL.md: adapter frontmatter may contain only name and description, found model',
    )
  })

  it('reports an unreadable or misdirected Codex config', () => {
    const missing = inSync()
    missing.configText = null
    expect(findAiConfigDrift(missing)).toContain(
      '.codex/config.toml: missing or unreadable Codex project configuration',
    )

    const wrong = inSync()
    wrong.configText = 'project_doc_fallback_filenames = ["AGENTS.md"]\n'
    expect(findAiConfigDrift(wrong)).toContain(
      '.codex/config.toml: must configure CLAUDE.md as the project instruction fallback',
    )
  })

  it('requires enough instruction bytes to load all of CLAUDE.md', () => {
    const input = inSync()
    input.configText =
      'project_doc_fallback_filenames = ["CLAUDE.md"]\nproject_doc_max_bytes = 16384\n'
    expect(findAiConfigDrift(input)).toContain(
      '.codex/config.toml: project_doc_max_bytes must be at least 29147 to load CLAUDE.md completely',
    )
  })

  // **Raising the limit is the fix that looks right and only works for a configured Codex.** One that never
  // loads .codex/config.toml falls back to the built-in default and reads a truncated document, silently —
  // so the root is held to the default and room comes from a nested CLAUDE.md instead. 32768 is written as a
  // literal here rather than imported: pinning it against the constant under test would assert nothing.
  it('refuses an instruction limit above Codex own default, however large the file', () => {
    const input = inSync()
    input.configText =
      'project_doc_fallback_filenames = ["CLAUDE.md"]\nproject_doc_max_bytes = 98304\n'
    expect(findAiConfigDrift(input)).toContain(
      ".codex/config.toml: project_doc_max_bytes may not exceed Codex's 32768-byte default — move a section into a nested CLAUDE.md instead of raising it",
    )
  })

  it('accepts the limit sitting exactly on the default', () => {
    const input = inSync()
    input.configText =
      'project_doc_fallback_filenames = ["CLAUDE.md"]\nproject_doc_max_bytes = 32768\n'
    input.canonicalGuidanceBytes = 32_768
    expect(findAiConfigDrift(input)).toEqual([])
  })

  it('rejects a root instruction file that takes precedence over the fallback', () => {
    const withAgents = inSync()
    withAgents.rootInstructionFiles = ['AGENTS.md']
    expect(findAiConfigDrift(withAgents)).toContain(
      'AGENTS.md: takes precedence over the configured CLAUDE.md fallback',
    )

    const withOverride = inSync()
    withOverride.rootInstructionFiles = ['AGENTS.override.md']
    expect(findAiConfigDrift(withOverride)).toContain(
      'AGENTS.override.md: takes precedence over the configured CLAUDE.md fallback',
    )
  })
})

// Claude Code loads a nested CLAUDE.md automatically on touching its tree; Codex loads one project doc and
// never sees it. So an unlisted nested file is guidance only half the tooling reads, with every gate green —
// and a listed file that has moved is guidance a session is told to open and cannot.
describe('findAiConfigDrift, directory guidance', () => {
  it('accepts a nested guidance file the root names', () => {
    expect(findAiConfigDrift(inSync())).toEqual([])
  })

  it('rejects a nested guidance file missing from the table', () => {
    const input = inSync()
    input.nestedGuidanceFiles = ['app/src/CLAUDE.md', 'src/CLAUDE.md']
    expect(findAiConfigDrift(input)).toContain(
      'src/CLAUDE.md: missing from the directory-guidance table in CLAUDE.md, so Codex never loads it',
    )
  })

  it('rejects a table entry whose file does not exist', () => {
    const input = inSync()
    input.nestedGuidanceFiles = []
    expect(findAiConfigDrift(input)).toContain(
      'CLAUDE.md: directory-guidance table names app/src/CLAUDE.md, which does not exist',
    )
  })

  // The root's own path must not be read as an entry, or the table could never be satisfied.
  it('does not treat the root CLAUDE.md as a nested entry', () => {
    const input = inSync()
    input.rootGuidanceText = 'Anything in `CLAUDE.md` stays authoritative.\n'
    input.nestedGuidanceFiles = []
    expect(findAiConfigDrift(input)).toEqual([])
  })
})

/** The fixture's settings with `attribution` replaced — or removed, when `attribution` is undefined. */
const withAttribution = (attribution: unknown): string => {
  const settings = JSON.parse(CLAUDE_SETTINGS) as Record<string, unknown>
  if (attribution === undefined) {
    delete settings.attribution
  } else {
    settings.attribution = attribution
  }
  return JSON.stringify(settings)
}

// The repository carries no AI-attribution lines, and a cloud session never sees anyone's user-level settings, so
// the project settings are the only place turning Claude Code's own lines off reaches every session. Each of the
// three values is held, because each one alone puts a line back: the commit trailer, the pull request line, and
// the session link a cloud session adds to its commits.
describe('findAiConfigDrift, attribution', () => {
  it('passes when all three attribution lines are turned off', () => {
    expect(findAiConfigDrift(inSync())).toEqual([])
  })

  it('rejects settings with no attribution block', () => {
    const input = inSync()
    input.claudeSettingsText = withAttribution(undefined)
    expect(findAiConfigDrift(input)).toEqual([
      '.claude/settings.json: attribution.commit must be "" so commits carry no attribution trailer',
      '.claude/settings.json: attribution.pr must be "" so pull requests carry no attribution line',
      '.claude/settings.json: attribution.sessionUrl must be false so cloud commits carry no session link',
    ])
  })

  it('rejects a commit trailer', () => {
    const input = inSync()
    input.claudeSettingsText = withAttribution({
      commit: 'Co-Authored-By: Claude <claude@anthropic.com>',
      pr: '',
      sessionUrl: false,
    })
    expect(findAiConfigDrift(input)).toEqual([
      '.claude/settings.json: attribution.commit must be "" so commits carry no attribution trailer',
    ])
  })

  it('rejects a pull request line', () => {
    const input = inSync()
    input.claudeSettingsText = withAttribution({
      commit: '',
      pr: 'Assisted by: Claude',
      sessionUrl: false,
    })
    expect(findAiConfigDrift(input)).toEqual([
      '.claude/settings.json: attribution.pr must be "" so pull requests carry no attribution line',
    ])
  })

  // Left unset, the link is included, so "absent" and "true" are the same failure.
  it.each([
    ['unset', { commit: '', pr: '' }],
    ['true', { commit: '', pr: '', sessionUrl: true }],
  ])('rejects a session link that is %s', (_label, attribution) => {
    const input = inSync()
    input.claudeSettingsText = withAttribution(attribution)
    expect(findAiConfigDrift(input)).toEqual([
      '.claude/settings.json: attribution.sessionUrl must be false so cloud commits carry no session link',
    ])
  })
})

// Each agent runtime provisions its cloud environment from its own place — Claude Code a SessionStart hook,
// Copilot a workflow job — and both are thin wrappers over one tracked script. A wrapper that stops calling it
// provisions nothing and reports nothing: the session starts without pwsh or the SDK and concludes the checks
// cannot run, which is the silence this guards.
// The hub guard refuses edits to the hub checkout only on the tools its matcher names, so the matcher is held
// whole: a tool dropped from it is an unrefused way to edit the hub that no session would notice.
describe('findAiConfigDrift, hub guard', () => {
  const guardMissing =
    '.claude/settings.json: no PreToolUse hook with matcher "Edit|Write|MultiEdit|NotebookEdit|Bash|PowerShell" runs app/scripts/hub-guard.mjs'

  it('passes when the guard runs on every tool that can edit a file or run git', () => {
    expect(findAiConfigDrift(inSync())).toEqual([])
  })

  it.each([
    ['a tool dropped from the matcher', (text: string) => text.replace('|NotebookEdit', '')],
    // Either shell runs git, and the desktop app on Windows offers PowerShell first.
    ['PowerShell dropped from the matcher', (text: string) => text.replace('|PowerShell', '')],
    [
      'the hook running another script',
      (text: string) => text.replace('hub-guard.mjs', 'other.mjs'),
    ],
    ['the hook under another event', (text: string) => text.replace('PreToolUse', 'PostToolUse')],
  ])('rejects %s', (_label, change) => {
    const input = inSync()
    input.claudeSettingsText = change(CLAUDE_SETTINGS)
    expect(findAiConfigDrift(input)).toContain(guardMissing)
  })
})

// What a developer lets Claude Code do is theirs to decide, in their own user or local settings — never in a
// file every clone receives.
describe('findAiConfigDrift, settings ownership', () => {
  it('rejects a permissions block in the tracked settings', () => {
    const input = inSync()
    const settings = JSON.parse(CLAUDE_SETTINGS) as Record<string, unknown>
    settings.permissions = { allow: ['Bash(npm test)'] }
    input.claudeSettingsText = JSON.stringify(settings)
    expect(findAiConfigDrift(input)).toEqual([
      '.claude/settings.json: holds "permissions"; what a developer allows belongs in their user or local settings',
    ])
  })

  it('rejects a committed settings.local.json, wherever it is', () => {
    const input = inSync()
    input.trackedFiles = [
      'README.md',
      '.claude/settings.local.json',
      'app/.claude/settings.local.json',
    ]
    expect(findAiConfigDrift(input)).toEqual([
      '.claude/settings.local.json: is committed; local settings are one developer’s and stay untracked',
      'app/.claude/settings.local.json: is committed; local settings are one developer’s and stay untracked',
    ])
  })

  it('accepts the tracked settings and other tracked files', () => {
    const input = inSync()
    input.trackedFiles = [
      '.claude/settings.json',
      '.claude/launch.json',
      'docs/settings.local.json.md',
    ]
    expect(findAiConfigDrift(input)).toEqual([])
  })
})

describe('findAiConfigDrift, environment wrappers', () => {
  it('passes when both tracked wrappers run the shared setup script', () => {
    expect(findAiConfigDrift(inSync())).toEqual([])
  })

  it('rejects a missing Claude Code settings file', () => {
    const input = inSync()
    input.claudeSettingsText = null
    expect(findAiConfigDrift(input)).toContain(
      '.claude/settings.json: missing, so a Claude Code cloud session never runs scripts/agent-setup.sh',
    )
  })

  it('rejects Claude Code settings that are not valid JSON', () => {
    const input = inSync()
    input.claudeSettingsText = '{ "hooks": '
    expect(findAiConfigDrift(input)).toEqual([
      expect.stringMatching(/^\.claude\/settings\.json: not valid JSON/),
    ])
  })

  it('rejects a SessionStart hook that runs something else', () => {
    const input = inSync()
    input.claudeSettingsText = CLAUDE_SETTINGS.replace('scripts/agent-setup.sh', 'scripts/other.sh')
    expect(findAiConfigDrift(input)).toContain(
      '.claude/settings.json: no SessionStart hook runs scripts/agent-setup.sh',
    )
  })

  // The script named under another event would run, just never at the moment a session is provisioned.
  it('rejects the script hooked to an event other than SessionStart', () => {
    const input = inSync()
    input.claudeSettingsText = CLAUDE_SETTINGS.replace('SessionStart', 'Stop')
    expect(findAiConfigDrift(input)).toContain(
      '.claude/settings.json: no SessionStart hook runs scripts/agent-setup.sh',
    )
  })

  it('rejects a missing Copilot setup workflow', () => {
    const input = inSync()
    input.copilotSetupText = null
    expect(findAiConfigDrift(input)).toContain(
      '.github/workflows/copilot-setup-steps.yml: missing, so a Copilot session never runs scripts/agent-setup.sh',
    )
  })

  // Copilot runs only the job with this exact name; any other job in the file is ignored.
  it('rejects a Copilot workflow whose job is named anything else', () => {
    const input = inSync()
    input.copilotSetupText = COPILOT_SETUP.replace('copilot-setup-steps:', 'setup:')
    expect(findAiConfigDrift(input)).toContain(
      '.github/workflows/copilot-setup-steps.yml: has no copilot-setup-steps job, the only one Copilot runs',
    )
  })

  it('rejects a Copilot job that never runs the script', () => {
    const input = inSync()
    input.copilotSetupText = COPILOT_SETUP.replace('bash scripts/agent-setup.sh', 'npm ci')
    expect(findAiConfigDrift(input)).toContain(
      '.github/workflows/copilot-setup-steps.yml: no step of the copilot-setup-steps job runs scripts/agent-setup.sh',
    )
  })

  // A comment naming the script is not a step running it.
  it('does not count the script named only in a comment', () => {
    const input = inSync()
    input.copilotSetupText = COPILOT_SETUP.replace(
      '      - run: bash scripts/agent-setup.sh\n',
      '      # bash scripts/agent-setup.sh\n      - run: npm ci\n',
    )
    expect(findAiConfigDrift(input)).toContain(
      '.github/workflows/copilot-setup-steps.yml: no step of the copilot-setup-steps job runs scripts/agent-setup.sh',
    )
  })

  it('rejects a Copilot workflow that is not valid YAML', () => {
    const input = inSync()
    input.copilotSetupText = 'jobs: [unclosed'
    expect(findAiConfigDrift(input)).toEqual([
      expect.stringMatching(/^\.github\/workflows\/copilot-setup-steps\.yml: invalid YAML/),
    ])
  })
})
