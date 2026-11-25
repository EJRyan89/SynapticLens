// Fails (exit 1) when Codex's skill adapters have drifted from the canonical Claude skills, when Codex can no
// longer load all of CLAUDE.md as the repository's project instructions, or when a nested CLAUDE.md is not
// named in the root's directory-guidance table — Claude Code loads one of those automatically and Codex never
// does, so an unlisted one is guidance only half the tooling can see. It also fails when Claude Code's or
// Copilot's environment wrapper stops running scripts/agent-setup.sh, and when Claude Code's project settings stop
// turning its commit, pull request and session-link attribution off.
//
// See app/scripts/lib/ai-config.mjs for the rules and why they are what they are. This file only gathers the
// filesystem facts and hands them over, so the judgement is unit-tested in app/src/__tests__/aiConfig.test.ts
// rather than reachable only by arranging a directory tree.
//
// Run via `npm run docs:check`.
import { readFileSync, readdirSync, lstatSync } from 'node:fs'
import { execFileSync } from 'node:child_process'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findAiConfigDrift } from './lib/ai-config.mjs'
import { isOtherCheckout } from './lib/worktree-layout.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')

/** Directories that hold no repository guidance and are expensive to walk. */
const UNWALKED = new Set([
  'node_modules',
  '.git',
  'dist',
  'release',
  'coverage',
  'publish',
  'obj',
  'bin',
])

/**
 * Every CLAUDE.md below the repository root, repo-relative with forward slashes. A task worktree nested in the
 * hub is a checkout of its own, and its CLAUDE.md files are that branch's, so the walk stops at one.
 */
function findNestedGuidance(dir, prefix = '') {
  const found = []
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.isDirectory()) {
      if (!UNWALKED.has(entry.name) && !isOtherCheckout(join(dir, entry.name))) {
        found.push(...findNestedGuidance(join(dir, entry.name), `${prefix}${entry.name}/`))
      }
    } else if (entry.name === 'CLAUDE.md' && prefix !== '') {
      found.push(`${prefix}CLAUDE.md`)
    }
  }
  return found
}
const canonicalRoot = join(repoRoot, '.claude', 'skills')
const adapterRoot = join(repoRoot, '.agents', 'skills')
const rootNames = new Set(readdirSync(repoRoot))
const rootInstructionFiles = ['AGENTS.override.md', 'AGENTS.md'].filter((name) =>
  rootNames.has(name),
)
const rootGuidanceText = readFileSync(join(repoRoot, 'CLAUDE.md'), 'utf8')
const canonicalGuidanceBytes = Buffer.byteLength(rootGuidanceText)
const nestedGuidanceFiles = findNestedGuidance(repoRoot)

/** A file's text, or null when it cannot be read — absent and unreadable are the same failure to every caller. */
function readOrNull(...segments) {
  try {
    return readFileSync(join(repoRoot, ...segments), 'utf8')
  } catch {
    return null
  }
}

const configText = readOrNull('.codex', 'config.toml')
const claudeSettingsText = readOrNull('.claude', 'settings.json')
// What a clone holds, which is the question for a committed local settings file — one on disk is the normal case.
const trackedFiles = execFileSync('git', ['-C', repoRoot, 'ls-files', '-z'], { encoding: 'utf8' })
  .split('\0')
  .filter(Boolean)
const copilotSetupText = readOrNull('.github', 'workflows', 'copilot-setup-steps.yml')

const canonicalNames = readdirSync(canonicalRoot, { withFileTypes: true })
  .filter((entry) => entry.isDirectory())
  .map((entry) => entry.name)

const adapterRootEntries = readdirSync(adapterRoot, { withFileTypes: true }).map((entry) => ({
  name: entry.name,
  isDirectory: entry.isDirectory(),
  isSymbolicLink: lstatSync(join(adapterRoot, entry.name)).isSymbolicLink(),
}))

const adapterNames = new Set(
  adapterRootEntries.filter((entry) => entry.isDirectory).map((entry) => entry.name),
)

const skills = {}
for (const name of canonicalNames) {
  if (!adapterNames.has(name)) {
    continue
  }

  const adapterDir = join(adapterRoot, name)
  const adapterFile = join(adapterDir, 'SKILL.md')
  skills[name] = {
    canonicalText: readFileSync(join(canonicalRoot, name, 'SKILL.md'), 'utf8'),
    adapterText: readFileSync(adapterFile, 'utf8'),
    adapterChildren: readdirSync(adapterDir),
    adapterFileIsSymbolicLink: lstatSync(adapterFile).isSymbolicLink(),
  }
}

const failures = findAiConfigDrift({
  configText,
  canonicalGuidanceBytes,
  rootInstructionFiles,
  canonicalNames,
  adapterRootEntries,
  skills,
  rootGuidanceText,
  nestedGuidanceFiles,
  claudeSettingsText,
  copilotSetupText,
  trackedFiles,
})

if (failures.length > 0) {
  console.error(`AI config check failed — ${failures.length} issue(s):`)
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  process.exit(1)
}

console.log(
  `AI config check passed — all ${canonicalGuidanceBytes} bytes of CLAUDE.md, ${nestedGuidanceFiles.length} nested guidance file(s) it lists, ${canonicalNames.length} Codex skill adapters, the Claude Code and Copilot environment wrappers are in sync, and Claude Code's attribution is off.`,
)
