import { describe, it, expect } from 'vitest'
import {
  readNpmGroups,
  readDependencies,
  findDependabotGroupDrift,
} from '../../scripts/lib/dependabot-groups.mjs'

// The drift this guards against is a scoped package whose Dependabot group is decided by a wildcard. It has
// happened once and cost a week to see: on 2026-08-22 `vitest` was raised in npm-lint-and-test while
// `@vitest/coverage-v8` — same cycle, same patch bump, listed in the same group as `@vitest/*` — fell through
// to the npm-scripts catch-all in a pull request of its own, splitting a lockstep pair.
//
// Fixtures are synthetic and expectations are independent literals: nothing here reads the shipped config or
// the shipped pair list, so a test cannot agree with a mistake by sharing its source.

const configWith = (...groupLines: string[]) =>
  [
    'version: 2',
    'updates:',
    '  - package-ecosystem: npm',
    '    directory: /app',
    '    groups:',
    ...groupLines,
    '  - package-ecosystem: nuget',
    '    directory: /',
  ].join('\n')

// A name alone takes `^1.0.0`; `[name, range]` states one, for the cases that are about the range itself.
type Declared = string | [name: string, range: string]

const entries = (declared: Declared[]) =>
  Object.fromEntries(declared.map((item) => (typeof item === 'string' ? [item, '^1.0.0'] : item)))

const manifest = (dependencies: Declared[], devDependencies: Declared[]) => ({
  dependencies: entries(dependencies),
  devDependencies: entries(devDependencies),
})

describe('readNpmGroups', () => {
  it('reads each group in file order with its patterns and dependency-type', () => {
    const declared = readNpmGroups(
      configWith(
        '      tests:',
        '        patterns: ["vitest", "@vitest/coverage-v8"]',
        '      leftovers:',
        '        dependency-type: development',
      ),
      '/app',
    )

    expect(declared.errors).toEqual([])
    expect(declared.groups.map((group) => group.name)).toEqual(['tests', 'leftovers'])
    expect(declared.groups[0].patterns).toEqual(['vitest', '@vitest/coverage-v8'])
    expect(declared.groups[0].dependencyType).toBeUndefined()
    expect(declared.groups[1].patterns).toEqual([])
    expect(declared.groups[1].dependencyType).toBe('development')
  })

  it('reports an ecosystem entry that is not there rather than reading an empty config as clean', () => {
    const declared = readNpmGroups(
      configWith('      tests:', '        patterns: ["vitest"]'),
      '/web',
    )

    expect(declared.groups).toEqual([])
    expect(declared.errors).toEqual(['no npm ecosystem entry for /web'])
  })

  // The real config writes its long lists this way — `patterns:` bare, the sequence beginning underneath and
  // wrapping across lines. The reader is hand-rolled (the parity group does no `npm ci`, so it can import no
  // YAML library), which makes this shape the one most worth pinning.
  it('reads a patterns sequence that spans several lines', () => {
    const declared = readNpmGroups(
      configWith(
        '      tests:',
        '        patterns:',
        '          ["vitest", "@vitest/coverage-v8",',
        '           "playwright", "@playwright/test"]',
        '        update-types: [minor, patch]',
      ),
      '/app',
    )

    expect(declared.errors).toEqual([])
    expect(declared.groups[0].patterns).toEqual([
      'vitest',
      '@vitest/coverage-v8',
      'playwright',
      '@playwright/test',
    ])
  })

  it('refuses a shape it cannot place instead of reading it as no patterns at all', () => {
    const declared = readNpmGroups(
      configWith('      tests:', '        patterns:', '          - "vitest"'),
      '/app',
    )

    expect(declared.groups).toEqual([])
    expect(declared.errors).toHaveLength(1)
    expect(declared.errors[0]).toContain('must be a flow sequence')
  })
})

describe('readDependencies', () => {
  it("tags each dependency with Dependabot's vocabulary rather than npm's", () => {
    const declared = readDependencies(manifest(['react'], ['vitest']))

    expect(declared).toEqual([
      { name: 'react', type: 'production', range: '^1.0.0' },
      { name: 'vitest', type: 'development', range: '^1.0.0' },
    ])
  })
})

describe('findDependabotGroupDrift', () => {
  // Neither fixture carries a `dependency-type` catch-all beside a pattern group any more. That shape is what
  // `eslint` proved unsafe on 2026-08-24 — see the overlap cases below — so a fixture built on it would be asserting against a
  // config the rules now reject, and every expectation here would be about the wrong failure.
  const namedExactly = configWith(
    '      tests:',
    '        patterns: ["vitest", "@vitest/*", "@vitest/coverage-v8"]',
  )

  const wildcardOnly = configWith('      tests:', '        patterns: ["vitest", "@vitest/*"]')

  it('passes when every scoped package is named in full', () => {
    const failures = findDependabotGroupDrift({
      configText: namedExactly,
      packageJson: manifest([], ['vitest', '@vitest/coverage-v8']),
    })

    expect(failures).toEqual([])
  })

  it('fails a scoped package left to a wildcard, and names the group that looks like it claims it', () => {
    const failures = findDependabotGroupDrift({
      configText: wildcardOnly,
      packageJson: manifest([], ['vitest', '@vitest/coverage-v8']),
      lockstepPairs: [],
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('@vitest/coverage-v8')
    expect(failures[0]).toContain('claimed only by a wildcard')
    expect(failures[0]).toContain('tests')
  })

  it('leaves an unscoped package on a wildcard alone — only scoped matching is in doubt', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith('      linting:', '        patterns: ["eslint*"]'),
      packageJson: manifest([], ['eslint-plugin-jsx-a11y']),
    })

    expect(failures).toEqual([])
  })

  it('accepts a scoped package claimed by dependency-type, which is not pattern matching', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith('      shipped:', '        dependency-type: production'),
      packageJson: manifest(['@microsoft/signalr'], []),
    })

    expect(failures).toEqual([])
  })

  it('does not count a pattern hit in a group whose dependency-type excludes the package', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith(
        '      shipped:',
        '        dependency-type: production',
        '        patterns: ["@types/node"]',
        '      leftovers:',
        '        dependency-type: development',
      ),
      packageJson: manifest([], ['@types/node']),
    })

    expect(failures).toEqual([])
  })

  it('fails a scoped package that no group claims at all', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith('      tests:', '        patterns: ["vitest"]'),
      packageJson: manifest([], ['vitest', '@types/node']),
    })

    expect(failures).toEqual([
      '@types/node is claimed by no group at all, so it is raised on its own',
    ])
  })

  it('fails a package named in two groups, where the lane depends on group order', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith(
        '      tests:',
        '        patterns: ["vitest"]',
        '      also-tests:',
        '        patterns: ["vitest"]',
      ),
      packageJson: manifest([], ['vitest']),
      lockstepPairs: [],
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('vitest is claimed by 2 groups')
    expect(failures[0]).toContain('tests, also-tests')
  })

  // The defect that shipped. `eslint` is unscoped, matches the first pattern of the first group, and still
  // landed in the `dependency-type: development` catch-all (2026-08-24) — so the lane was never decided by the
  // name. Nothing here models which group Dependabot would pick: the rule is that no package may be claimed
  // twice, which is what makes the question stop mattering.
  it('fails a package claimed by both a pattern group and a dependency-type catch-all', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith(
        '      linting:',
        '        patterns: ["eslint*"]',
        '      leftovers:',
        '        dependency-type: development',
      ),
      packageJson: manifest([], ['eslint']),
      lockstepPairs: [],
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('eslint is claimed by 2 groups')
    expect(failures[0]).toContain('linting, leftovers')
  })

  it('fails an unscoped package no group claims, not only a scoped one', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith('      tests:', '        patterns: ["vitest"]'),
      packageJson: manifest([], ['vitest', 'knip']),
    })

    expect(failures).toEqual(['knip is claimed by no group at all, so it is raised on its own'])
  })

  it('passes when pattern groups partition the dependencies and one type group takes production', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith(
        '      shipped:',
        '        dependency-type: production',
        '      linting:',
        '        patterns: ["eslint*", "knip"]',
        '      utilities:',
        '        patterns: ["yaml", "tree-kill"]',
      ),
      packageJson: manifest(['react'], ['eslint', 'knip', 'yaml', 'tree-kill']),
    })

    expect(failures).toEqual([])
  })

  it('fails a group naming a package the manifest no longer depends on', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith('      tests:', '        patterns: ["vitest", "karma"]'),
      packageJson: manifest([], ['vitest']),
    })

    expect(failures).toEqual(['group tests names karma, which app/package.json does not depend on'])
  })

  it('fails a lockstep pair that would be raised in two pull requests', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith(
        '      tests:',
        '        patterns: ["jest"]',
        '      harnesses:',
        '        patterns: ["jest-environment-jsdom"]',
      ),
      packageJson: manifest([], ['jest', 'jest-environment-jsdom']),
      lockstepPairs: [['jest', 'jest-environment-jsdom']],
    })

    expect(failures).toEqual([
      'lockstep pair jest / jest-environment-jsdom resolves to tests and harnesses; ' +
        'raised separately they can merge mismatched',
    ])
  })

  // The drift this half catches is the one no group can: `playwright` was declared `^1.56.1` while
  // `@playwright/test` was `^1.63.0`. They shared a group, they shared a resolved version, every gate was
  // green — and the ranges still permitted a tree where one half was older than the other.
  it('fails a lockstep pair that shares a group but declares two ranges', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith('      tests:', '        patterns: ["jest", "jest-cli"]'),
      packageJson: manifest(
        [],
        [
          ['jest', '^1.56.1'],
          ['jest-cli', '^1.63.0'],
        ],
      ),
      lockstepPairs: [['jest', 'jest-cli']],
    })

    expect(failures).toEqual([
      'lockstep pair jest / jest-cli declares ^1.56.1 and ^1.63.0; one group raises them together, ' +
        'but two ranges admit a resolution where one half is older than the other',
    ])
  })

  it('passes a lockstep pair that shares both a group and a range', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith('      tests:', '        patterns: ["jest", "jest-cli"]'),
      packageJson: manifest(
        [],
        [
          ['jest', '^1.63.0'],
          ['jest-cli', '^1.63.0'],
        ],
      ),
      lockstepPairs: [['jest', 'jest-cli']],
    })

    expect(failures).toEqual([])
  })

  // Two guarantees, reported as two failures: a pair can be split across groups and mis-ranged at once, and
  // fixing either one alone still leaves the other live.
  it('reports the group split and the range mismatch separately when a pair breaks both', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith(
        '      tests:',
        '        patterns: ["jest"]',
        '      harnesses:',
        '        patterns: ["jest-cli"]',
      ),
      packageJson: manifest(
        [],
        [
          ['jest', '^1.56.1'],
          ['jest-cli', '^1.63.0'],
        ],
      ),
      lockstepPairs: [['jest', 'jest-cli']],
    })

    expect(failures).toHaveLength(2)
    expect(failures[0]).toContain('resolves to tests and harnesses')
    expect(failures[1]).toContain('declares ^1.56.1 and ^1.63.0')
  })

  it('ignores a pair whose members are not both dependencies any more', () => {
    const failures = findDependabotGroupDrift({
      configText: configWith('      tests:', '        patterns: ["jest"]'),
      packageJson: manifest([], ['jest']),
      lockstepPairs: [['jest', 'jest-environment-jsdom']],
    })

    expect(failures).toEqual([])
  })

  // The shipped pair list is exercised through its effect rather than restated: this reproduces the exact
  // split Dependabot performed on 2026-08-22 and expects the default rules to catch it.
  it('catches the vitest / coverage-v8 split using the pairs it ships with', () => {
    const failures = findDependabotGroupDrift({
      configText: wildcardOnly,
      packageJson: manifest([], ['vitest', '@vitest/coverage-v8']),
    })

    // `@vitest/coverage-v8` resolves to nothing rather than to a catch-all: a wildcard is exactly the claim
    // this file refuses to trust, so the pair is reported as unresolved on one side.
    expect(failures).toContainEqual(
      expect.stringContaining(
        'lockstep pair vitest / @vitest/coverage-v8 resolves to tests and no group',
      ),
    )
  })
})
