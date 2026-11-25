import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { afterAll, beforeAll, describe, expect, it } from 'vitest'
import { withCertificateLock } from './certificateLock.js'

// A Vitest suite inside `smoke/`, which is otherwise a Playwright directory — the file name is what keeps the
// two runners apart. Playwright's `testMatch` is `**/*.spec.ts` and cannot match `.unit.test.ts`, and
// `vite.config.js` names this pattern explicitly. The module under test is worth unit-testing here rather than
// through a flow because it contains no Playwright and no packaged app: it is a mutex, and mutual exclusion is
// exactly the kind of guarantee a flow cannot demonstrate.
//
// **This is the assertion the reverted parallel attempt did not have.** Two workers passed eleven times locally
// and failed on the first CI run, because a passing suite says nothing about whether two critical sections
// overlapped — only that neither happened to lose. The first test below states the property directly.

const delay = (ms: number): Promise<void> => new Promise((resolve) => setTimeout(resolve, ms))

describe('withCertificateLock', () => {
  let directory: string

  beforeAll(() => {
    directory = mkdtempSync(join(tmpdir(), 'synapticlens-lock-test-'))
  })

  afterAll(() => {
    rmSync(directory, { recursive: true, force: true })
  })

  it('does not let two holders run at the same time', async () => {
    const target = join(directory, 'exclusion')
    const events: string[] = []
    const section = (name: string) => async (): Promise<void> => {
      events.push(`${name} enter`)
      // Long enough that an unlocked pair would certainly interleave, short enough to cost nothing.
      await delay(60)
      events.push(`${name} exit`)
    }

    await Promise.all([
      withCertificateLock(section('first'), target),
      withCertificateLock(section('second'), target),
    ])

    // Stated without naming a winner: which caller acquires first is not defined, and asserting an order would
    // be asserting scheduling rather than exclusion. What must hold is that one section closed before the
    // other opened.
    expect(events).toHaveLength(4)
    expect(events[0].endsWith(' enter')).toBe(true)
    expect(events[1]).toBe(events[0].replace(' enter', ' exit'))
    expect(events[3]).toBe(events[2].replace(' enter', ' exit'))
  })

  it('releases the lock when the operation throws', async () => {
    const target = join(directory, 'throwing')

    await expect(
      withCertificateLock(async () => {
        throw new Error('mint failed')
      }, target),
    ).rejects.toThrow('mint failed')

    // A failed mint must not wedge the suite. Deliberately no wall-clock assertion — the convention here is
    // bounds on patience, never a claim about how long something took. A leaked lock would hold this call for
    // the full `stale` window and the test would fail on Vitest's own timeout, which is the right instrument.
    await expect(withCertificateLock(async () => 'recovered', target)).resolves.toBe('recovered')
  })

  it('returns what the operation returned', async () => {
    const target = join(directory, 'value')

    await expect(withCertificateLock(async () => 'a thumbprint', target)).resolves.toBe(
      'a thumbprint',
    )
  })
})
