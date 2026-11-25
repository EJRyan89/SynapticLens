// Fails (exit 1) when a workflow runs a check that `scripts/check.ps1` does not, so "CI runs locally" stays a
// fact rather than a claim that decays.
//
// The rule: every `run:` step in .github/workflows is either an invocation of check.ps1 (or package.ps1, the
// same pattern for releases), or it is provisioning/presentation and named in ALLOWED below. Adding a real check
// straight to a workflow fails this until it is put in the script — which is the only way a human running
// check.ps1 can trust they ran what CI runs.
//
// Deliberately textual rather than a YAML parse: the question is "what commands does this file run", and a
// scanner that needs a dependency to answer it is a worse trade than one that reads lines. It is also the only
// thing that works here — the parity group does no `npm ci`, so a dependency import fails on the runner while
// passing locally. That is gated by check-parity-imports.mjs now, after the rule was broken twice while stated
// only in headers like this one.
import { readFileSync, readdirSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const workflowDir = join(repoRoot, '.github', 'workflows')

// The workflows that run checks. release.yml is deliberately out of scope: it is a publishing pipeline, and its
// build half already goes through package.ps1 — the rest (version stamping, checksums, `gh release create`) is
// release plumbing with no local-check equivalent to single-source.
//
// **Every other workflow is in scope, and the list is the enumeration rather than the judgement.** mutation.yml
// and smoke.yml both ran real checks while unscanned, so a command added to either was invisible to this gate
// for no reason anyone had argued — the rule "every check a workflow runs is a check.ps1 invocation" does not
// hold if two of the four files it applies to are not read.
const CHECK_WORKFLOWS = [
  'ci.yml',
  'copilot-setup-steps.yml',
  'monitoring.yml',
  'mutation.yml',
  'smoke.yml',
]

/** Commands a workflow may run directly, with why each is not a check. */
const ALLOWED = [
  // Provisioning: restores the pinned tools the checks then use.
  { match: /^dotnet tool restore$/, why: 'provisioning' },
  // Provisioning for an agent's environment: the toolchain the checks then use, and nothing it asserts.
  { match: /^bash scripts\/agent-setup\.sh$/, why: 'provisioning an agent environment' },
  // The release path already follows this pattern — package.ps1 is its own source of truth.
  { match: /package\.ps1/, why: 'packaging entry point' },
  // The check runner itself.
  { match: /check\.ps1/, why: 'the check runner' },
  // Platform-specific binary fetch. The scan itself is in check.ps1 (secrets group).
  {
    match: /gitleaks\/releases\/download/,
    why: 'pinned binary download (the scan is in check.ps1)',
  },
  // Decides which checks to run, and is therefore not one. It asserts nothing about the code and cannot fail a
  // build; its only output is whether a diff is documentation only. The judgement it encodes is unit-tested in
  // app/src/__tests__/changedScope.test.ts, which is where a filter this consequential belongs — running it
  // through check.ps1 would mean the script deciding whether to run itself.
  { match: /changed-scope\.mjs/, why: 'selects which checks apply; not a check' },
  // Renders a check's existing output as review comments. It asserts nothing about the code and cannot fail a
  // build for a mutation score — the check it reports on is `check.ps1 -Group mutation`, which ran in the job
  // this one takes its artifact from. The selection logic is unit-tested in
  // app/src/__tests__/mutationSurvivors.test.ts, which is where the part that can be wrong belongs.
  { match: /post-mutation-survivors\.mjs/, why: "presents a check's findings; not a check" },
  // Reports a run's *outcome* — it runs only after a job has already concluded, reads that conclusion and
  // writes it somewhere a person will see it. It asserts nothing about the code and cannot fail a build; what
  // can be wrong is which issue it lands on and how it words a conclusion, so that is a pure lib
  // (app/scripts/lib/scheduled-failure.mjs) with a vitest suite, matching post-mutation-survivors.mjs.
  { match: /report-scheduled-failure\.mjs/, why: "reports a run's outcome; not a check" },
  // Locates the report inside the downloaded artifact for the line above. Only the assignment needs naming —
  // the guard clause beside it is already NOISE, which covers `if`.
  { match: /^REPORT=/, why: 'locates the artifact for the presenter above' },
  // CI presentation only — findings, not checks.
  { match: /GITHUB_STEP_SUMMARY/, why: 'step summary' },
  { match: /GITHUB_OUTPUT/, why: 'step output' },
]

/** Every command line inside a `run:` block, with the file and line it came from. */
function runCommands(text, file) {
  const lines = text.split('\n')
  const found = []
  for (let i = 0; i < lines.length; i++) {
    const inline = lines[i].match(/^\s*(?:- )?run:\s*(\S.*)$/)
    if (inline && inline[1] !== '|' && inline[1] !== '>') {
      found.push({ file, line: i + 1, cmd: inline[1].trim() })
      continue
    }
    if (!/^\s*(?:- )?run:\s*[|>]/.test(lines[i])) continue

    // Block scalar: everything indented deeper than the `run:` key belongs to it. Shell line-continuations are
    // joined first, so `cmd \` + `  --flag` is judged as the one command it actually is rather than as a
    // mystery fragment.
    const indent = lines[i].search(/\S/)
    let pending = null
    for (let j = i + 1; j < lines.length; j++) {
      if (lines[j].trim() === '') continue
      if (lines[j].search(/\S/) <= indent) break

      const trimmed = lines[j].trim()
      if (pending) {
        pending.cmd += ' ' + trimmed.replace(/\\$/, '').trim()
      } else {
        pending = { file, line: j + 1, cmd: trimmed.replace(/\\$/, '').trim() }
      }
      if (!trimmed.endsWith('\\')) {
        found.push(pending)
        pending = null
      }
    }
    if (pending) {
      found.push(pending)
    }
  }
  return found
}

/** A shell line that is control flow or output rather than a command worth single-sourcing. */
const NOISE =
  /^(#|echo\b|\{|\}|fi\b|then\b|else\b|done\b|do\b|VER=|if\b|\|\||&&|\)|exit\b|'''|```|")/

const offenders = []
for (const name of readdirSync(workflowDir).filter((f) => CHECK_WORKFLOWS.includes(f))) {
  const text = readFileSync(join(workflowDir, name), 'utf8')
  for (const { file, line, cmd } of runCommands(text, name)) {
    if (NOISE.test(cmd)) continue
    if (ALLOWED.some((a) => a.match.test(cmd))) continue
    offenders.push(`${file}:${line}  ${cmd.slice(0, 96)}`)
  }
}

if (offenders.length > 0) {
  console.error(
    `Workflow parity check failed — ${offenders.length} step(s) run a check that check.ps1 does not:`,
  )
  for (const o of offenders) {
    console.error(`  ${o}`)
  }
  console.error(
    '\nMove the command into scripts/check.ps1 and have the workflow call it, or — if it is',
  )
  console.error(
    'provisioning or presentation rather than a check — add it to ALLOWED in this file with a reason.',
  )
  process.exit(1)
}
console.log('Workflow parity check passed — every workflow check runs through scripts/check.ps1.')
