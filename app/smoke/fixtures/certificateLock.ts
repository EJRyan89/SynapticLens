import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { lock } from 'proper-lockfile'

/**
 * Serialises access to `Cert:\CurrentUser\My`, the one resource this suite cannot isolate. A per-run
 * certificate subject stops two runs *selecting* or *sweeping* each other's; it does nothing about two
 * processes writing the store at once, which is what this covers.
 *
 * **Scoped per user, because the resource is** — `tmpdir()` is per-user on Windows exactly as the store is, so
 * one lock file spans every worker of every run in every worktree. That also keeps `-Group smoke` exempt from
 * `check.ps1`'s single-run lock: this holds for seconds of certificate work, not a whole suite.
 */
const CERTIFICATE_STORE_LOCK = join(tmpdir(), 'synapticlens-smoke-certificate-store')

/**
 * Dead-holder recovery, and nothing else: a Playwright timeout kills the process outright and must not wedge
 * every later run.
 *
 * **`proper-lockfile` keeps a live lock young with a `setTimeout`, which is why `certificates.ts` must shell
 * out asynchronously.** A blocked event loop cannot fire the refresher, so a synchronous critical section would
 * age its own lock out and admit a second worker. `UPDATE_MS` sits well under the window so several refreshes
 * can be missed before anything is judged dead.
 */
const STALE_MS = 30_000
const UPDATE_MS = 5_000

/** A bound on patience: long enough that a queued mint plus one stale recovery waits rather than failing. */
const RETRIES = { retries: 20, factor: 1.4, minTimeout: 250, maxTimeout: 5_000, randomize: true }

/**
 * Run one operation with exclusive access to the certificate store.
 *
 * `lockTarget` lets the unit test prove exclusion against a path of its own, rather than contending with a
 * real smoke run on the same machine. This is a mutex keyed by a path; the mechanism is the same either way.
 */
export async function withCertificateLock<T>(
  operation: () => Promise<T>,
  lockTarget: string = CERTIFICATE_STORE_LOCK,
): Promise<T> {
  // Losing the lock while holding it means the critical section ran unprotected, so it is recorded and raised
  // rather than swallowed — a silent compromise is indistinguishable from the bug this prevents. It cannot be
  // thrown from here: this fires on a timer, outside any call stack that could catch it.
  let compromised: Error | undefined
  const release = await lock(lockTarget, {
    // The lock names a resource in the OS certificate store, not a file on disk, so there is nothing for
    // `proper-lockfile` to resolve and no reason to require the path to exist.
    realpath: false,
    stale: STALE_MS,
    update: UPDATE_MS,
    retries: RETRIES,
    onCompromised: (error: Error) => {
      compromised = error
    },
  })

  try {
    const result = await operation()
    if (compromised !== undefined) {
      throw new Error(
        `The certificate store lock was compromised while held, so the store may have been written ` +
          `concurrently: ${compromised.message}`,
      )
    }
    return result
  } finally {
    // A compromised lock is already gone or taken over, and releasing it throws — which would replace the real
    // failure above with a confusing one.
    if (compromised === undefined) {
      await release()
    }
  }
}
