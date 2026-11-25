import { describe, it, expect } from 'vitest'
import { findDocsScopeViolations, readWorkflowJobs } from '../../scripts/lib/docs-scope.mjs'

// `ci.yml` skips Backend Checks and Frontend Checks when the diff is documentation only. That is safe *only*
// while something still validates prose — the `docs` group — and while that group is not hollow. Both
// regressions are silent: a dropped workflow step reads as one fewer line, and an emptied `Invoke-Docs` still
// looks like a gating group to check-gate-inventory.mjs. So the cases below are all about what must fail.

/** A workflow with one gated job and one ungated job that runs the docs group. */
const goodWorkflow = `name: CI
on:
  pull_request:
jobs:
  backend:
    name: Backend Checks
    needs: changes
    if: needs.changes.outputs.docs_only != 'true'
    steps:
      - run: ./scripts/check.ps1 -Group backend
        shell: pwsh
  scans:
    name: Repository Scans
    needs: changes
    steps:
      - run: ./scripts/check.ps1 -Group parity
        shell: pwsh
      - if: '!cancelled()'
        run: ./scripts/check.ps1 -Group docs
        shell: pwsh
`

const goodCheckScript = `function Invoke-Docs {
  if (-not (Test-Path (Join-Path $app 'node_modules'))) {
    Invoke-Step 'npm ci' { npm ci } -WorkingDirectory $app
  }
  Invoke-Step 'docs:check' { npm run docs:check } -WorkingDirectory $app
  Invoke-Step 'skills and scripts call npx --no-install' {
    $scanned = Get-ChildItem -Recurse -Include *.md, *.ps1 -Path .claude/skills, .agents/skills, scripts
  }
}
`

const workflowsOf = (text: string) => [{ name: 'ci.yml', text }]

describe('readWorkflowJobs', () => {
  it('reports each job, whether it is gated on docs_only, and the commands its steps run', () => {
    const jobs = readWorkflowJobs(goodWorkflow)

    expect(jobs.map((job) => job.name)).toEqual(['backend', 'scans'])
    expect(jobs[0].gated).toBe(true)
    expect(jobs[1].gated).toBe(false)
    expect(jobs[1].steps.map((step) => step.run)).toEqual([
      './scripts/check.ps1 -Group parity',
      './scripts/check.ps1 -Group docs',
    ])
  })

  it('reads a step-level condition separately from its job', () => {
    const jobs = readWorkflowJobs(`name: CI
on:
  pull_request:
jobs:
  scans:
    steps:
      - if: needs.changes.outputs.docs_only != 'true'
        run: ./scripts/check.ps1 -Group docs
`)

    expect(jobs[0].gated).toBe(false)
    expect(jobs[0].steps[0].gated).toBe(true)
  })
})

describe('findDocsScopeViolations', () => {
  it('passes when an ungated step runs the docs group and the group is populated', () => {
    expect(
      findDocsScopeViolations({
        workflows: workflowsOf(goodWorkflow),
        checkScript: goodCheckScript,
      }),
    ).toEqual([])
  })

  it('fails when nothing runs the docs group, which is how the skip becomes a hole', () => {
    const failures = findDocsScopeViolations({
      workflows: workflowsOf(goodWorkflow.replace('-Group docs', '-Group duplication')),
      checkScript: goodCheckScript,
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toMatch(/-Group docs/)
  })

  it('fails when the only docs-group step is itself skipped for a documentation-only change', () => {
    // The circular case: the one check that survives the skip, skipped by the same condition.
    const failures = findDocsScopeViolations({
      workflows: workflowsOf(
        goodWorkflow.replace("'!cancelled()'", "needs.changes.outputs.docs_only != 'true'"),
      ),
      checkScript: goodCheckScript,
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toMatch(/-Group docs/)
  })

  it('fails when the docs group runs only inside a job that is itself gated', () => {
    const failures = findDocsScopeViolations({
      workflows: workflowsOf(
        goodWorkflow
          .replace('-Group backend', '-Group docs')
          .replace(/ {6}- if.*\n {8}run:.*-Group docs\n/, ''),
      ),
      checkScript: goodCheckScript,
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toMatch(/-Group docs/)
  })

  it('ignores a workflow that no pull request triggers, so a scheduled run cannot stand in for the gate', () => {
    const scheduled = goodWorkflow.replace('  pull_request:', '  schedule:')
    const failures = findDocsScopeViolations({
      workflows: workflowsOf(scheduled),
      checkScript: goodCheckScript,
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toMatch(/-Group docs/)
  })

  it('fails when the docs group stops running the documentation checks', () => {
    const hollow = goodCheckScript.replace('npm run docs:check', 'npm run lint')

    const failures = findDocsScopeViolations({
      workflows: workflowsOf(goodWorkflow),
      checkScript: hollow,
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toMatch(/docs:check/)
  })

  it('fails when the docs group stops reading the skill trees', () => {
    const failures = findDocsScopeViolations({
      workflows: workflowsOf(goodWorkflow),
      checkScript: goodCheckScript.replace('.claude/skills, .agents/skills', '.'),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toMatch(/\.claude\/skills/)
  })

  it('fails when there is no docs group at all, rather than reporting a body it never found', () => {
    const failures = findDocsScopeViolations({
      workflows: workflowsOf(goodWorkflow),
      checkScript: 'function Invoke-Frontend {\n  Invoke-Step 1\n}\n',
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toMatch(/Invoke-Docs/)
  })

  it('reads only the docs group, so a doc check living in another group does not vouch for it', () => {
    // The pre-2026-09 arrangement: docs:check inside the frontend group, which a documentation-only run skips.
    const elsewhere = `function Invoke-Docs {\n  Invoke-Step 'x' { npm run lint }\n}\nfunction Invoke-Frontend {\n  Invoke-Step 'docs:check' { npm run docs:check }\n  $skills = '.claude/skills, .agents/skills'\n}\n`

    const failures = findDocsScopeViolations({
      workflows: workflowsOf(goodWorkflow),
      checkScript: elsewhere,
    })

    expect(failures).toHaveLength(2)
  })
})
