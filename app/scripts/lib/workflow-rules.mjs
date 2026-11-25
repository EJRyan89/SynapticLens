// The workflow reader check-workflow-rules.mjs runs every rule over, and the rules whose judgement is more than a
// lookup — the two cache rules and the two permission rules — kept apart from that script's filesystem walk so the judgement is unit-tested in app/src/__tests__/workflowRules.test.ts rather than
// reachable only by editing a real workflow.
//
// **No dependency, deliberately**: the parity group runs it with no `npm ci`, and check-parity-imports.mjs gates
// that.

/** A line's indent, or null when the line is blank or a whole-line comment and so has nothing to place. */
function contentIndent(line) {
  if (!line.trim() || line.trim().startsWith('#')) return null
  return line.length - line.trimStart().length
}

/**
 * Records `line` on `step` when it is the step's `uses:` or `run:` key, returning the key it opens either way so
 * the caller knows which block the lines below it belong to. Only `uses`, `run` and `with` are read.
 */
function readStepKey(step, line) {
  const key = line.replace(/:.*$/, '')
  if (key === 'uses' || key === 'run') step[key] = line.slice(key.length + 1).trim()
  return key
}

/** A `with:` value with any trailing comment removed. */
const bare = (value) => (value ?? '').replace(/\s+#.*$/, '').trim()

/** A block scalar's indicator — `|`, `>-`, `|2` — the whole of a `run:` value whose script is on the lines below. */
const BLOCK_SCALAR = /^[|>][-+]?\d*$/

/**
 * Reads the shape these workflows are written in: `{ triggers, hasPermissions, permissions, jobs }`, where
 * `permissions` maps each workflow-level scope to its access (a shorthand such as `write-all` under `*`), each
 * job carries `{ needs, hasTimeout, permissions, steps }` — its own `permissions:` read the same way, and empty
 * when it declares none — and each step `{ uses, run, with }`. `run` is the value as written: for a block scalar,
 * its indicator and then each line of the script, whole-line comments and blank lines left out.
 *
 * It asserts the indentation it expects rather than tolerating variation. A parser that quietly mis-read a file
 * would turn every rule into a pass, which is the failure check-workflow-rules.mjs exists to prevent.
 */
export function readWorkflow(text, file) {
  const lines = text.split(/\r?\n/)
  const out = { triggers: [], hasPermissions: false, permissions: {}, jobs: {} }
  let section = null
  let job = null
  let jobKey = null
  let step = null
  let stepKey = null
  // The column of the `run:` key whose block scalar is being read, or null outside one.
  let runBlock = null

  for (const [n, line] of lines.entries()) {
    const indent = contentIndent(line)
    if (indent === null) continue
    const body = line.trim()

    if (runBlock !== null) {
      if (indent > runBlock) {
        step.run += '\n' + body
        continue
      }
      runBlock = null
    }

    if (indent === 0) {
      section = body.replace(/:.*$/, '')
      if (section === 'permissions') {
        out.hasPermissions = true
        const shorthand = bare(body.slice('permissions:'.length))
        if (shorthand) out.permissions['*'] = shorthand
      }
      job = null
      step = null
      continue
    }

    if (section === 'on' && indent === 2) {
      out.triggers.push(body.replace(/:.*$/, ''))
      continue
    }

    if (section === 'permissions' && indent === 2) {
      const scope = body.replace(/:.*$/, '')
      out.permissions[scope] = bare(body.slice(scope.length + 1))
      continue
    }

    if (section !== 'jobs') continue

    if (indent === 2) {
      job = body.replace(/:$/, '')
      out.jobs[job] = { needs: [], hasTimeout: false, permissions: {}, steps: [] }
      jobKey = null
      step = null
      continue
    }

    if (!job) {
      throw new Error(`${file}:${n + 1} content under jobs: before any job was named`)
    }

    if (indent === 4) {
      step = null
      jobKey = body.replace(/:.*$/, '')
      if (jobKey === 'needs') {
        out.jobs[job].needs = body
          .slice('needs:'.length)
          .replace(/#.*$/, '')
          .replace(/[[\]]/g, ' ')
          .split(',')
          .map((s) => s.trim())
          .filter(Boolean)
      } else if (jobKey === 'timeout-minutes') {
        out.jobs[job].hasTimeout = true
      } else if (jobKey === 'permissions') {
        const shorthand = bare(body.slice('permissions:'.length))
        if (shorthand) out.jobs[job].permissions['*'] = shorthand
      }
      continue
    }

    if (indent === 6 && jobKey === 'permissions') {
      const scope = body.replace(/:.*$/, '')
      out.jobs[job].permissions[scope] = bare(body.slice(scope.length + 1))
      continue
    }

    // A step opens at indent 6 with a list marker, its keys at 8 and the keys of its `with:` block at 10.
    if (indent === 6 && jobKey === 'steps' && body.startsWith('- ')) {
      step = { uses: '', run: '', with: {} }
      out.jobs[job].steps.push(step)
      stepKey = readStepKey(step, body.slice(2))
    } else if (indent === 8 && step) {
      stepKey = readStepKey(step, body)
    } else {
      if (indent === 10 && step && stepKey === 'with') {
        const key = body.replace(/:.*$/, '')
        step.with[key] = body.slice(key.length + 1).trim()
      }
      continue
    }

    if (stepKey === 'run' && BLOCK_SCALAR.test(step.run)) runBlock = 8
  }

  return out
}

/**
 * One problem string per toolchain setup step in `workflow` that restores no dependency cache, each naming
 * `file` and the job.
 *
 * `actions/setup-node` must declare `cache`, or it re-downloads the dependency tree every run.
 * `actions/setup-dotnet` must declare `cache: true`, which keys NuGet's global package folder on the tracked
 * `packages.lock.json` files. A hand-written `actions/cache` step does not satisfy it: the key is then whatever
 * the step chose, and a key that leaves out the lock files misses a re-pin that moves only transitive versions.
 *
 * **Except in a job that can restore nothing, where it is the other way round.** setup-dotnet's post step fails
 * the job when the package folder does not exist, which is every cache miss in a job that restored nothing, so
 * there the action's cache is refused and an `actions/cache` step on that folder, keyed on the lock files, is
 * required — its save warns on an absent path instead. The one such job is the diff-scoped mutation run
 * (`check.ps1 … -Since`), which skips when its diff changed no line of the mutated project.
 */
export function findUncachedToolchains(workflow, file) {
  const problems = []
  for (const [name, job] of Object.entries(workflow.jobs)) {
    const mayRestoreNothing = job.steps.some((step) => RESTORE_MAY_SKIP.test(step.run))
    const cachesNuGet = job.steps.some(
      (step) =>
        step.uses.startsWith('actions/cache@') &&
        bare(step.with.path) === NUGET_FOLDER &&
        bare(step.with.key).includes(LOCK_FILE_HASH),
    )
    for (const step of job.steps) {
      if (step.uses.startsWith('actions/setup-node') && step.with.cache === undefined) {
        problems.push(file + '  job ' + name + ' runs actions/setup-node without cache')
      }
      if (!step.uses.startsWith('actions/setup-dotnet')) continue
      const actionCaches = bare(step.with.cache) === 'true'
      if (!mayRestoreNothing && !actionCaches) {
        problems.push(file + '  job ' + name + ' runs actions/setup-dotnet without cache: true')
      }
      if (mayRestoreNothing && actionCaches) {
        problems.push(
          file +
            '  job ' +
            name +
            ' can restore nothing, so actions/setup-dotnet with cache: true fails it in the post step',
        )
      }
      if (mayRestoreNothing && !cachesNuGet) {
        problems.push(
          file +
            '  job ' +
            name +
            ' can restore nothing and has no actions/cache step on ' +
            NUGET_FOLDER +
            ' keyed on ' +
            LOCK_FILE_HASH,
        )
      }
    }
  }
  return problems
}

/**
 * One problem string per write access `workflow` grants at workflow level, each naming `file` and the scope.
 *
 * A workflow-level grant reaches every job, including one added later for a purpose that never needed it, so
 * a write is declared on the job that uses it — `contents: write`, `id-token: write` and `attestations: write`
 * on the job that attests and publishes a release. The two grants behave identically until a second job
 * exists, which is why nothing but this rule notices one sitting at the wrong level.
 */
export function findWorkflowLevelWrites(workflow, file) {
  return Object.entries(workflow.permissions)
    .filter(([, access]) => access === 'write' || access === 'write-all')
    .map(([scope, access]) =>
      scope === '*'
        ? file + '  grants permissions: ' + access + ' to every job'
        : file +
          '  grants ' +
          scope +
          ': ' +
          access +
          ' to every job; declare it on the job that uses it',
    )
}

/**
 * One problem string per job in `workflow` that holds a write able to sign or publish — `contents`, `id-token`
 * or `attestations`, or the `write-all` shorthand — and also runs project code, each naming `file`, the job, the
 * scopes and the first step that runs it.
 *
 * A job granted `id-token: write` puts the means to mint an OIDC token in every step's environment, not only in
 * the step that signs, so any dependency code that runs in the job — an install script, a test, the packaging
 * toolchain — could sign build provenance for bytes the workflow never built, and with `contents: write` publish
 * them. So the job that attests and publishes runs none: it downloads what a read-only job built and uploaded.
 *
 * **A checkout counts as project code by itself.** Once the repository is on disk any `run:` can execute it, and
 * a rule that tried to tell which command does would be guessing; a job that publishes has nothing to check out.
 * Provisioning a toolchain, a local action, and a script naming npm, npx, node, dotnet or a project script count
 * as well, so a job that fetches its code some other way is still caught by what it runs.
 *
 * Other writes — `pull-requests` to post a review, `issues` to file a scheduled failure — are left alone: they
 * cannot vouch for an artefact, and the jobs holding them run project code by design.
 */
export function findSigningJobsRunningProjectCode(workflow, file) {
  const problems = []
  for (const [name, job] of Object.entries(workflow.jobs)) {
    const held = Object.entries(job.permissions)
      .filter(([scope, access]) =>
        scope === '*'
          ? access === 'write-all'
          : SIGNING_SCOPES.includes(scope) && access === 'write',
      )
      .map(([scope, access]) => (scope === '*' ? access : scope + ': ' + access))
    if (!held.length) continue
    const code = job.steps.map(projectCode).find(Boolean)
    if (!code) continue
    problems.push(
      file +
        '  job ' +
        name +
        ' holds ' +
        held.join(', ') +
        ' and runs project code (' +
        code +
        '); attest and publish from a job that runs none',
    )
  }
  return problems
}

/** The scopes whose write lets a job vouch for or publish an artefact. */
const SIGNING_SCOPES = ['contents', 'id-token', 'attestations']

/** Actions that put the repository's code, or a toolchain to run it, on the runner. */
const PROJECT_CODE_ACTIONS = /^(actions\/checkout|actions\/setup-node|actions\/setup-dotnet)@|^\.\//

/** A script that runs project code: a package manager, the runtimes, or a script of this repository. */
const PROJECT_CODE_RUN = /\b(npm|npx|node|dotnet)\b|\.ps1\b|\bscripts\//

/** How `step` runs project code, as it would be named in a problem, or null when it runs none. */
function projectCode(step) {
  const uses = bare(step.uses)
  if (PROJECT_CODE_ACTIONS.test(uses)) return uses
  const script = step.run.replace(/^[|>][-+]?\d*\n/, '').replaceAll('\n', ' ')
  return PROJECT_CODE_RUN.test(script) ? script : null
}

/** A check.ps1 invocation that can end without restoring a package: the diff-scoped mutation run. */
const RESTORE_MAY_SKIP = /check\.ps1\b.*\s-Since\b/

/** NuGet's global package folder, spelled as an `actions/cache` path. */
const NUGET_FOLDER = '~/.nuget/packages'

/** The key fragment that ties a NuGet cache to the tracked lock files, as setup-dotnet's own key is tied. */
const LOCK_FILE_HASH = "hashFiles('**/packages.lock.json')"
