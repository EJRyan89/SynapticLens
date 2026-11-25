import { describe, it, expect } from 'vitest'
import {
  readNodeScripts,
  readImportSpecifiers,
  findParityImportViolations,
} from '../../scripts/lib/parity-imports.mjs'

// The parity group runs with no `npm ci`, so a dependency import in one of its scripts is green on a developer
// machine and ERR_MODULE_NOT_FOUND on the runner. The rule sat in two file headers and was broken twice anyway
// — once by check-workflow-rules.mjs, once by check-dependabot-groups.mjs — which is why it is gated now.
//
// Fixtures are synthetic and expectations are independent literals: nothing here reads the real check.ps1 or
// the real scripts, so a test cannot agree with a mistake by sharing its source.

const parityFunction = [
  'function Invoke-Parity {',
  "  Invoke-Step 'workflow parity' { npm run workflows:check } -WorkingDirectory $app",
  '}',
].join('\n')

const filesystem = (files: Record<string, string>) => (path: string) => files[path] ?? null

describe('readNodeScripts', () => {
  it('reads every chained script in order', () => {
    expect(readNodeScripts('node scripts/a.mjs && node scripts/b.mjs')).toEqual([
      'scripts/a.mjs',
      'scripts/b.mjs',
    ])
  })

  it('reads nothing from a command that is not there', () => {
    expect(readNodeScripts(undefined)).toEqual([])
  })
})

describe('readImportSpecifiers', () => {
  it('reads named, default, bare and dynamic imports alike', () => {
    const source = [
      "import { readFileSync } from 'node:fs'",
      "import helper from './lib/helper.mjs'",
      "import 'node:process'",
      "const lazy = await import('./lib/lazy.mjs')",
    ].join('\n')

    expect(readImportSpecifiers(source)).toEqual([
      'node:fs',
      './lib/helper.mjs',
      'node:process',
      './lib/lazy.mjs',
    ])
  })

  it('ignores an import that is only mentioned in a comment', () => {
    const source = [
      "// import { parse } from 'yaml' would fail on a bare runner",
      "import 'node:fs'",
    ].join('\n')

    expect(readImportSpecifiers(source)).toEqual(['node:fs'])
  })
})

describe('findParityImportViolations', () => {
  const packageJson = { scripts: { 'workflows:check': 'node scripts/check-a.mjs' } }

  it('passes when everything resolves from node itself or from a sibling', () => {
    const failures = findParityImportViolations({
      checkScript: parityFunction,
      packageJson,
      readFile: filesystem({
        'scripts/check-a.mjs': "import { readFileSync } from 'node:fs'\nimport './lib/a.mjs'",
        'scripts/lib/a.mjs': "import { posix } from 'node:path'",
      }),
    })

    expect(failures).toEqual([])
  })

  // Both real occurrences were in a lib/ helper rather than in the entry script, so a check that stopped at
  // the named entries would have caught neither.
  it('follows relative imports, so a dependency hidden one level down is still caught', () => {
    const failures = findParityImportViolations({
      checkScript: parityFunction,
      packageJson,
      readFile: filesystem({
        'scripts/check-a.mjs': "import './lib/a.mjs'",
        'scripts/lib/a.mjs': "import { parse } from 'yaml'",
      }),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('scripts/lib/a.mjs')
    expect(failures[0]).toContain("imports 'yaml'")
  })

  it('fails a script the command names but the checkout does not have', () => {
    const failures = findParityImportViolations({
      checkScript: parityFunction,
      packageJson,
      readFile: filesystem({}),
    })

    expect(failures).toEqual(['scripts/check-a.mjs is run by workflows:check but is not there'])
  })

  it('terminates on a cycle rather than walking it forever', () => {
    const failures = findParityImportViolations({
      checkScript: parityFunction,
      packageJson,
      readFile: filesystem({
        'scripts/check-a.mjs': "import './lib/a.mjs'",
        'scripts/lib/a.mjs': "import '../check-a.mjs'",
      }),
    })

    expect(failures).toEqual([])
  })

  // Without this the walk could cover a script nothing runs any more and report clean forever, which is the
  // same silent-pass shape the rule exists to stop.
  it('refuses to report clean when the parity group no longer runs the script it walks', () => {
    const failures = findParityImportViolations({
      checkScript: "function Invoke-Parity {\n  Invoke-Step 'other' { npm run something:else }\n}",
      packageJson,
      readFile: filesystem({ 'scripts/check-a.mjs': "import { parse } from 'yaml'" }),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('no longer runs')
  })

  it('refuses to report clean when the command runs no scripts at all', () => {
    const failures = findParityImportViolations({
      checkScript: parityFunction,
      packageJson: { scripts: { 'workflows:check': 'echo nothing' } },
      readFile: filesystem({}),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('runs no .mjs scripts')
  })
})
