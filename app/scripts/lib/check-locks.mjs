// Keeps `scripts/check.ps1`'s two lock scopes from collapsing back into one.
//
// **The failure is silent and was expensive once.** It is tempting to let `-Group smoke` take no lock at all, on
// the reading that it shares none of the cross-worktree resources — true — but its packaging step runs
// `npm ci`, which removes `app/node_modules` before repopulating it. A frontend step starting inside that window finds no tool
// at all. On 2026-08-30 that failed six frontend steps at once with every backend step passing, and the run
// that caused it looked perfectly healthy from the other terminal.
//
// Nothing observable distinguishes the fixed script from the broken one on a green run, which is why this is
// a guard rather than a comment: "smoke takes no lock" reads as the simpler, more obviously-correct code.

/** Whole-line comments removed, so prose about a lock cannot stand in for taking one. */
function withoutComments(scriptText) {
  return scriptText
    .split(/\r?\n/)
    .filter((line) => !/^\s*#/.test(line))
    .join('\n')
}

/**
 * Every way `check.ps1`'s locking has lost a scope, as messages. Empty means intact.
 *
 * `scriptText` is the raw contents of `scripts/check.ps1`.
 */
export function findLockDrift(scriptText) {
  const source = withoutComments(scriptText)
  const failures = []

  // 1. Two distinct lock files, in two distinct places. The cross-worktree one lives in the common git
  //    directory; the checkout one in the working tree, which is what makes worktrees independent of it.
  const checkout = /\$checkoutLockPath\s*=\s*Join-Path\s+\$repo\s+'\.checkout-lock'/.test(source)
  const cross = /\$lockPath\s*=\s*Join-Path\s+\$commonDir[^\n]*'\.check-lock'/.test(source)
  if (!checkout) {
    failures.push(
      'check.ps1 no longer takes a checkout-scoped lock in $repo, so a smoke run and a gating run in one ' +
        'checkout can again pull app/node_modules out from under each other.',
    )
  }
  if (!cross) {
    failures.push(
      'check.ps1 no longer takes a lock in the common git directory, so two worktrees can again contend on ' +
        "InspectCode's shell cache.",
    )
  }
  if (!checkout || !cross) {
    return failures
  }

  // 2. **The checkout lock is taken unconditionally**, and that is the whole fix. Guarding it with $smokeOnly
  //    — the shape the cross-worktree lock legitimately has — restores the original bug while looking
  //    symmetrical and tidy.
  const checkoutIndex = source.search(/\$checkoutLockPath\s*=/)
  const crossIndex = source.search(/\$lockPath\s*=\s*Join-Path\s+\$commonDir/)
  const checkoutBlock = source.slice(
    checkoutIndex,
    crossIndex > checkoutIndex ? crossIndex : undefined,
  )
  if (/if\s*\(\s*-not\s+\$smokeOnly\s*\)/.test(checkoutBlock)) {
    failures.push(
      'the checkout lock is guarded by $smokeOnly, which exempts smoke from the one scope it must not be ' +
        'exempt from — its `npm ci` is what breaks a concurrent run in the same checkout.',
    )
  }

  // 3. The cross-worktree lock stays exempt for smoke. Losing *that* is the opposite mistake: it costs the
  //    ability to smoke in one tree while another gates, which is worth having since smoke is the slowest.
  const crossBlock = source.slice(crossIndex === -1 ? 0 : crossIndex)
  if (!/if\s*\(\s*-not\s+\$smokeOnly\s*\)/.test(crossBlock)) {
    failures.push(
      'the cross-worktree lock is no longer exempt for smoke, so a smoke run in one worktree now blocks on a ' +
        'gating run in another — the exemption that made the split worth having.',
    )
  }

  // 4. Both handles are released on exit. One disposed and one forgotten leaves a lock nothing can clear
  //    short of ending the session, and it would show up as "another run holds the lock" with no other run.
  for (const handle of ['$script:CheckLock', '$script:CheckoutLock']) {
    // `.replace` already escapes the `$`; a second backslash in front of the interpolation would make the
    // pattern "a literal backslash, then end-of-line", which matches nothing and reports both handles leaked
    // on a script where both are released. That is what it did on this file's first run.
    const disposed = new RegExp(`${handle.replace(/\$/g, '\\$')}\\.Dispose\\(\\)`)
    if (!disposed.test(source)) {
      failures.push(`${handle} is never disposed, so its lock outlives the run that took it.`)
    }
  }

  return failures
}
