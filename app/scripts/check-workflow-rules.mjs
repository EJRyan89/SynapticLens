// Holds nine workflow invariants nothing else checks, each of which fails silently in the direction that looks
// fine:
//
//   1. Every job in a pull-request workflow declares `needs: changes`, or it runs on a Dependabot pull request
//      the gate exists to have stopped. Presence in the file, not placement — ci.yml refuses in a step,
//      smoke.yml skips at job level, and both are legitimate.
//   2. Every job declares `timeout-minutes`, or it inherits GitHub's six-hour default.
//   3. Every `actions/setup-node` declares `cache`, or it re-downloads the dependency tree every run.
//   4. Every `actions/setup-dotnet` declares `cache: true`, keyed on the tracked lock files — rule 3's
//      counterpart. lib/workflow-rules.mjs says why a hand-written `actions/cache` step does not count, and why
//      a job that can restore nothing needs exactly that step instead, or the action's post step fails it.
//   5. Every `actions/checkout` declares `persist-credentials`, or the token is left in .git/config.
//   6. Every workflow declares `permissions`. Presence, not value: an over-privileged token behaves
//      identically to a correct one until abused, so the value is judged where a write is granted — rule 8.
//   7. Every action outside this repository is pinned to a full-length commit SHA with a `# vX.Y.Z` comment.
//      The repository setting refuses an unpinned one only once a run starts; lib/action-pins.mjs says why the
//      comment is part of the rule.
//   8. No workflow grants a write at workflow level; the job that needs one declares it, as release.yml's
//      publish job declares `contents`, `id-token` and `attestations`. lib/workflow-rules.mjs says why.
//   9. No job that holds one of those three writes runs project code — checks out, provisions a toolchain, or
//      runs npm, node, dotnet or a project script — or any dependency the build runs could sign provenance for
//      bytes the workflow never built. lib/workflow-rules.mjs says what counts.
//
// **No dependency, deliberately**: this runs in the `parity` group, which does no `npm ci`, so an import would
// resolve on a developer machine and fail on a bare runner. `check-parity-imports.mjs` gates that.
//
// The reader in lib/workflow-rules.mjs understands one shape — two-space indent, jobs at one level, steps at another — and
// **throws on anything it cannot place**, so a file it does not understand fails loudly instead of passing.
//
// **Concurrency is deliberately not a rule here.** `ci.yml`, `smoke.yml` and `release.yml` each declare a group
// for a reason of their own — cancel a superseded pull-request run, never cancel a release — and the scheduled
// workflows share no state across runs, so requiring the declaration there would force a no-op that reads as a
// decision.
import { readFileSync, readdirSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findUnpinnedActions } from './lib/action-pins.mjs'
import {
  findSigningJobsRunningProjectCode,
  findUncachedToolchains,
  findWorkflowLevelWrites,
  readWorkflow,
} from './lib/workflow-rules.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const workflowDir = join(repoRoot, '.github', 'workflows')

const GATE_JOB = 'changes'

const problems = []
const covered = []
const files = readdirSync(workflowDir).filter((f) => f.endsWith('.yml') || f.endsWith('.yaml'))

if (!files.length) {
  console.error('No workflow files found — the scan is looking in the wrong place.')
  process.exit(1)
}

for (const file of files) {
  const raw = readFileSync(join(workflowDir, file), 'utf8')
  const wf = readWorkflow(raw, file)

  problems.push(...findUnpinnedActions(raw, file))

  if (!wf.hasPermissions) {
    problems.push(file + '  declares no workflow-level permissions')
  }
  problems.push(...findWorkflowLevelWrites(wf, file))
  problems.push(...findSigningJobsRunningProjectCode(wf, file))

  for (const [name, job] of Object.entries(wf.jobs)) {
    if (!job.hasTimeout) {
      problems.push(file + '  job ' + name + ' does not declare timeout-minutes')
    }

    for (const step of job.steps) {
      if (
        step.uses.startsWith('actions/checkout') &&
        step.with['persist-credentials'] === undefined
      ) {
        problems.push(file + '  job ' + name + ' checks out without declaring persist-credentials')
      }
    }
  }

  problems.push(...findUncachedToolchains(wf, file))

  if (!wf.triggers.includes('pull_request')) continue

  // Both halves of the Dependabot gate, checked as substrings rather than by re-implementing GitHub's
  // expression semantics. The point is that deleting either one fails the build, not that this file can
  // evaluate the condition.
  for (const marker of ['dependabot[bot]', 'RUN_DEPENDABOT_CI']) {
    if (!raw.includes(marker)) {
      problems.push(file + '  is triggered by pull_request but never mentions ' + marker)
    }
  }

  const jobNames = Object.keys(wf.jobs)
  if (!jobNames.includes(GATE_JOB)) {
    problems.push(
      file + '  has a pull_request trigger but no ' + GATE_JOB + ' job to carry the gate',
    )
    continue
  }

  for (const name of jobNames) {
    if (name !== GATE_JOB && !wf.jobs[name].needs.includes(GATE_JOB)) {
      problems.push(file + '  job ' + name + ' does not declare needs: ' + GATE_JOB)
    }
  }

  const gated = jobNames.length - 1
  covered.push(file + ' (' + gated + ' gated ' + (gated === 1 ? 'job' : 'jobs') + ')')
}

if (problems.length) {
  console.error('Workflow rules FAILED:\n')
  for (const p of problems) console.error('  ' + p)
  console.error(
    '\nEvery job in a pull_request workflow must declare needs: changes, so a gated-off Dependabot' +
      '\npull request skips the whole file — see the changes job in .github/workflows/ci.yml.' +
      '\n\nEvery job everywhere must declare timeout-minutes, every checkout persist-credentials,' +
      '\nevery workflow permissions, and node and dotnet jobs must cache. A write permission is' +
      '\ngranted on the job that uses it, never at workflow level, and a job holding contents,' +
      '\nid-token or attestations write runs no project code.' +
      '\n\nEvery action from outside this repository must be pinned as owner/repo@<40-char sha> # vX.Y.Z.',
  )
  process.exit(1)
}

console.log(
  'Workflow rules check passed — ' +
    covered.join(', ') +
    ' all route through ' +
    GATE_JOB +
    ', timeouts, permissions and checkout credentials are declared, every write is granted per job, no job' +
    ' that can sign or publish runs project code, node and' +
    ' dotnet jobs cache, and every' +
    ' action is pinned to a commit SHA.',
)
