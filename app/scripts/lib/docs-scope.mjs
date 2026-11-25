// Keeps the documentation-only fast path honest: `ci.yml` skips Backend Checks and Frontend Checks when the
// diff is prose, and that is safe only while something else still validates prose.
//
// Two regressions would open a hole with every gate green, and neither is visible in a diff:
//
//   1. **Nothing runs `-Group docs`.** The step is deleted, moved into a job that is itself skipped for a
//      documentation-only change, or moved to a workflow no pull request triggers. The skipped jobs report
//      "skipped", which satisfies branch protection, so the pull request goes green having validated nothing.
//   2. **The group is hollow.** A step is moved back out of `Invoke-Docs` into `Invoke-Frontend`, where a
//      documentation-only run never reaches it. `check-gate-inventory.mjs` cannot see this: a group with one
//      remaining non-advisory step still reads as gating.
//
// So this asserts the two halves the skip depends on — the group is *invoked* somewhere a documentation-only
// pull request reaches, and the group still *contains* the checks prose can break. It is the same shape as
// `parityRunsTheScript` in parity-imports.mjs: a guard that vouches for something has to check that the thing
// it vouches for actually runs.
//
// **No dependency, deliberately**: this runs in the `parity` group, which does no `npm ci`, so an import would
// resolve on a developer machine and fail on a bare runner. `check-parity-imports.mjs` gates that.
//
// The reader below places what it understands and ignores what it does not. That direction is chosen: an
// unrecognised line means one fewer `-Group docs` sighting, which fails this check rather than passing it. The
// one shape it must not miss is a condition, so `if:` is read as a block scalar as well as inline — `ci.yml`
// writes both.

/** The condition that skips a job for a documentation-only change. Matched on the output name, not the value. */
const DOCS_ONLY = /docs_only/

/** The invocation this whole fast path depends on existing. */
const RUNS_DOCS_GROUP = /check\.ps1\s+-Group\s+docs\b/

/** A `pull_request` workflow is the only kind that can gate a pull request, so only those count. */
const PULL_REQUEST_TRIGGER = 'pull_request'

const BLOCK_SCALAR = /^[|>][+-]?$/

/**
 * A key's value, folding a block scalar into one line so a condition or a command spanning several lines is
 * read as the single thing it is. Returns `[value, lastLineIndex]`.
 */
function readScalar(lines, index, keyIndent, inlineValue) {
  if (!BLOCK_SCALAR.test(inlineValue.trim())) {
    return [inlineValue.trim(), index]
  }

  const parts = []
  let last = index
  for (let j = index + 1; j < lines.length; j++) {
    if (lines[j].trim() === '') {
      continue
    }
    if (lines[j].length - lines[j].trimStart().length <= keyIndent) {
      break
    }
    parts.push(lines[j].trim())
    last = j
  }
  return [parts.join(' '), last]
}

/**
 * Every job in a workflow, as `{ name, gated, steps }`, where `gated` says the job or step is skipped for a
 * documentation-only change and each step carries the command it runs.
 */
export function readWorkflowJobs(text) {
  const lines = text.replaceAll('\r\n', '\n').split('\n')
  const jobs = []
  let section = null
  let job = null
  let step = null

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i]
    if (line.trim() === '' || line.trim().startsWith('#')) {
      continue
    }

    const indent = line.length - line.trimStart().length
    const body = line.trim()

    if (indent === 0) {
      section = body.replace(/:.*$/, '')
      job = null
      step = null
      continue
    }
    if (section !== 'jobs') {
      continue
    }

    if (indent === 2) {
      job = { name: body.replace(/:$/, ''), gated: false, steps: [] }
      jobs.push(job)
      step = null
      continue
    }
    if (job === null) {
      continue
    }

    // A job-level key. `steps:` falls through to the branch below on its children.
    if (indent === 4) {
      step = null
      const condition = /^if:\s*(.*)$/.exec(body)
      if (condition) {
        const [value, last] = readScalar(lines, i, 4, condition[1])
        i = last
        job.gated = DOCS_ONLY.test(value)
      }
      continue
    }

    // A step begins at the dash; its remaining keys sit two columns deeper.
    const isStepStart = indent === 6 && body.startsWith('- ')
    if (isStepStart) {
      step = { gated: false, run: '' }
      job.steps.push(step)
    }
    if (step === null) {
      continue
    }

    const keyIndent = isStepStart ? indent + 2 : indent
    const entry = /^(?:- )?([a-z-]+):\s*(.*)$/.exec(body)
    if (entry === null) {
      continue
    }

    const [, key, inline] = entry
    if (key !== 'if' && key !== 'run') {
      continue
    }

    const [value, last] = readScalar(lines, i, keyIndent, inline)
    i = last
    if (key === 'if') {
      step.gated = DOCS_ONLY.test(value)
    } else {
      step.run = value
    }
  }

  return jobs
}

/** The triggers a workflow declares. */
function readTriggers(text) {
  const lines = text.replaceAll('\r\n', '\n').split('\n')
  const triggers = []
  let inOn = false
  for (const line of lines) {
    if (line.trim() === '' || line.trim().startsWith('#')) {
      continue
    }
    const indent = line.length - line.trimStart().length
    if (indent === 0) {
      inOn = line.trim().replace(/:.*$/, '') === 'on'
      continue
    }
    if (inOn && indent === 2) {
      triggers.push(line.trim().replace(/:.*$/, ''))
    }
  }
  return triggers
}

/**
 * The body of a `check.ps1` function, or null when it has none. Non-greedy to the first closing brace in the
 * first column, which is where these functions end and nowhere inside one.
 */
function readFunctionBody(checkScript, name) {
  return (
    new RegExp(`function\\s+${name}\\s*\\{([\\s\\S]*?)\\n\\}`).exec(checkScript ?? '')?.[1] ?? null
  )
}

/**
 * What the `docs` group must still hold for a documentation-only run to mean anything: the check that reads
 * every path a Markdown file cites and the two skill trees, and the grep that holds a skill or a script to
 * `npx --no-install`. Named by what they read rather than by their step titles, which carry no guarantee.
 */
const DOCS_GROUP_MUST_RUN = [
  { needle: 'npm run docs:check', what: 'the four Markdown checks in `docs:check`' },
  {
    needle: '.claude/skills',
    what: 'the grep that holds skills and `scripts/` to `npx --no-install`',
  },
]

/**
 * Everything that would make `ci.yml`'s documentation-only skip unsafe, as human-readable failures.
 *
 * `workflows` is `{ name, text }` per file under `.github/workflows`; `checkScript` is `scripts/check.ps1`.
 */
export function findDocsScopeViolations({ workflows, checkScript }) {
  const failures = []

  const reached = []
  for (const workflow of workflows) {
    if (!readTriggers(workflow.text).includes(PULL_REQUEST_TRIGGER)) {
      continue
    }
    for (const job of readWorkflowJobs(workflow.text)) {
      for (const step of job.steps) {
        if (RUNS_DOCS_GROUP.test(step.run) && !job.gated && !step.gated) {
          reached.push(`${workflow.name}:${job.name}`)
        }
      }
    }
  }

  if (reached.length === 0) {
    failures.push(
      'no pull-request job runs `check.ps1 -Group docs` unconditionally — Backend Checks and Frontend ' +
        'Checks skip for a documentation-only change and report "skipped", which satisfies branch ' +
        'protection, so nothing would validate the prose that changed',
    )
  }

  const body = readFunctionBody(checkScript, 'Invoke-Docs')
  if (body === null) {
    failures.push(
      'scripts/check.ps1 declares no `Invoke-Docs`, so the group the documentation-only path depends on ' +
        'does not exist',
    )
    return failures
  }

  for (const { needle, what } of DOCS_GROUP_MUST_RUN) {
    if (!body.includes(needle)) {
      failures.push(
        `\`Invoke-Docs\` no longer runs ${what} (\`${needle}\`) — a documentation-only pull request skips ` +
          'every other group, so a check moved out of this one is a check that stops running on exactly the ' +
          'changes it exists for',
      )
    }
  }

  return failures
}
