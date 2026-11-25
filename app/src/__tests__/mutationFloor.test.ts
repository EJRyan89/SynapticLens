import { describe, it, expect } from 'vitest'
import { findFloorDrift, readEnforcedFloors } from '../../scripts/lib/mutation-floor.mjs'

// The drift this guards against is a prose copy of the mutation floor left behind by a change to the config —
// which has happened: `Invoke-Mutation`'s comment said `break` was 0 and that the score did not gate, for the
// two weeks after the floor was raised to 70.

const config = (breakAt: number) =>
  JSON.stringify({ 'stryker-config': { thresholds: { high: 80, low: 70, break: breakAt } } })

const script = (breakAt: number, ceiling = 226) =>
  [
    `    $strykerArgs += @('--break-at', '${breakAt}')`,
    `  [int]$compileErrorCeiling = ${ceiling}`,
  ].join('\n')

const doc = (text: string) => ({ name: 'design.md', text })

/** Every claim, stated correctly for a codebase floor of 70, a diff floor of 0 and a ceiling of 226. */
const bothClaims =
  'Its floor is overridden to 0 — a diff can hold five. The monthly run enforces the floor of 70, ' +
  'and fails above a ceiling of 226 uncompilable mutants.'

describe('readEnforcedFloors', () => {
  it('reads the codebase floor from the config and the diff floor from the script', () => {
    expect(readEnforcedFloors({ strykerConfig: config(70), checkScript: script(0) })).toEqual({
      codebase: 70,
      diff: 0,
      ceiling: 226,
    })
  })

  it('reports a missing source rather than defaulting, since a check comparing against nothing cannot fail', () => {
    expect(readEnforcedFloors({ strykerConfig: '{}', checkScript: 'no arguments here' })).toEqual({
      codebase: null,
      diff: null,
      ceiling: null,
    })
  })

  it('reads the argument the script passes, not a comment discussing it', () => {
    // check.ps1 discusses `--break-at 0` in two comments above the line that passes it, so a looser pattern
    // pins the documentation against a comment. Both are prose; only one of them runs.
    const commentedScript = [
      '  # **The survivors are the output worth reading.** `--break-at 0` means the number gates nothing.',
      "    $strykerArgs += @('--break-at', '3')",
    ].join('\n')

    expect(
      readEnforcedFloors({ strykerConfig: '{"stryker-config":{}}', checkScript: commentedScript })
        .diff,
    ).toBe(3)
  })
})

describe('findFloorDrift', () => {
  it('passes when both documented floors match their sources', () => {
    const failures = findFloorDrift({
      strykerConfig: config(70),
      checkScript: script(0),
      inventoryDoc: doc(bothClaims),
    })

    expect(failures).toEqual([])
  })

  it('fails when the documented codebase floor is stale', () => {
    const failures = findFloorDrift({
      strykerConfig: config(75),
      checkScript: script(0),
      inventoryDoc: doc(bothClaims),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('75')
    expect(failures[0]).toContain('70')
  })

  it('fails when the documented diff floor is stale', () => {
    const failures = findFloorDrift({
      strykerConfig: config(70),
      checkScript: script(1),
      inventoryDoc: doc(bothClaims),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('--break-at')
  })

  it('reads a claim that wraps across a line, which is how design.md actually writes it', () => {
    const wrapped =
      'Its floor is overridden to 0. The monthly run enforces the floor of\n  70, above a ceiling of 226.'

    expect(
      findFloorDrift({
        strykerConfig: config(70),
        checkScript: script(0),
        inventoryDoc: doc(wrapped),
      }),
    ).toEqual([])
  })

  it('reads a claim written with bold markers around the number', () => {
    const bolded =
      'Its floor is overridden to **0**, the monthly run enforces the floor of **70**, ' +
      'and it fails above a ceiling of **226**.'

    expect(
      findFloorDrift({
        strykerConfig: config(70),
        checkScript: script(0),
        inventoryDoc: doc(bolded),
      }),
    ).toEqual([])
  })

  it('fails when the inventory doc stops stating the codebase floor at all', () => {
    // The failure that matters most: a doc saying nothing would otherwise pass, and a check that cannot fail is
    // indistinguishable from one with nothing to find.
    const failures = findFloorDrift({
      strykerConfig: config(70),
      checkScript: script(0),
      inventoryDoc: doc(
        'Its floor is overridden to 0, above a ceiling of 226, and the monthly run is stricter.',
      ),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('design.md')
  })

  it('fails when the inventory doc stops stating the diff floor at all', () => {
    const failures = findFloorDrift({
      strykerConfig: config(70),
      checkScript: script(0),
      inventoryDoc: doc('The monthly run enforces the floor of 70, above a ceiling of 226.'),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('design.md')
  })

  it('fails when a source cannot be read, rather than passing against nothing', () => {
    const failures = findFloorDrift({
      strykerConfig: '{}',
      checkScript: 'no arguments here',
      inventoryDoc: doc(bothClaims),
    })

    expect(failures).toHaveLength(3)
    expect(failures.join(' ')).toContain('stryker-config.json')
    expect(failures.join(' ')).toContain('check.ps1')
  })

  it('fails when the documented ceiling is stale', () => {
    // The number most likely to move, since it moves whenever the source shapes that produce uncompilable
    // mutants do — and a stale copy reads as a measurement someone has re-taken when nobody has.
    const failures = findFloorDrift({
      strykerConfig: config(70),
      checkScript: script(0, 300),
      inventoryDoc: doc(bothClaims),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('226')
    expect(failures[0]).toContain('300')
  })

  it('fails when the inventory doc stops stating the ceiling at all', () => {
    const failures = findFloorDrift({
      strykerConfig: config(70),
      checkScript: script(0),
      inventoryDoc: doc('Its floor is overridden to 0. The monthly run enforces the floor of 70.'),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('design.md')
  })

  it('reads the ceiling the script assigns, not a comment discussing it', () => {
    // Invoke-Mutation's comment beside the assignment quotes the measured figures, so a looser pattern pins the
    // document against prose rather than against what runs — the same trap `--break-at` already had.
    const commented = [
      '  # 337 at the measurement that found this, and 226 once the two files were restructured.',
      '  [int]$compileErrorCeiling = 226',
    ].join('\n')

    expect(
      readEnforcedFloors({ strykerConfig: '{"stryker-config":{}}', checkScript: commented })
        .ceiling,
    ).toBe(226)
  })

  it('does not require a narrative doc to state a floor', () => {
    const failures = findFloorDrift({
      strykerConfig: config(70),
      checkScript: script(0),
      inventoryDoc: doc(bothClaims),
      narrativeDocs: [{ name: 'CONTRIBUTING.md', text: 'The floor is in `stryker-config.json`.' }],
    })

    expect(failures).toEqual([])
  })

  it('holds a narrative doc to any floor it does state', () => {
    const failures = findFloorDrift({
      strykerConfig: config(70),
      checkScript: script(0),
      inventoryDoc: doc(bothClaims),
      narrativeDocs: [{ name: 'CONTRIBUTING.md', text: 'It enforces the floor of 65.' }],
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('CONTRIBUTING.md')
  })
})
