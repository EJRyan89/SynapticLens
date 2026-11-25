import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'
import { findLockDrift } from '../../scripts/lib/check-locks.mjs'

// `check.ps1` holds two locks with different scopes, and a green run exercises neither. Collapsing them back
// into one is the tidier-looking code and restores a bug that cost an investigation: smoke's packaging step
// runs `npm ci`, which removes `app/node_modules` before repopulating, so a gating run in the same checkout
// loses its tools mid-flight. These cases are all about what must fail.

/** A check.ps1 with both scopes intact, for removing one piece at a time. */
const intact = `
$smokeOnly = $groups -and @($groups | Where-Object { $_ -ne 'smoke' }).Count -eq 0

$checkoutLockPath = Join-Path $repo '.checkout-lock'
try {
  $script:CheckoutLock = [System.IO.File]::Open($checkoutLockPath, 'OpenOrCreate', 'ReadWrite', 'None')
}
catch {
  Write-Host 'Another check.ps1 run is already using this checkout.'
  exit 1
}

$lockPath = Join-Path $commonDir.Trim() '.check-lock'
if (-not $smokeOnly) {
  try {
    $script:CheckLock = [System.IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None')
  }
  catch {
    Write-Host 'Another check.ps1 run holds the cross-worktree lock.'
    exit 1
  }
}
$null = Register-EngineEvent -SourceIdentifier Exiting -Action {
  if ($script:CheckLock) { $script:CheckLock.Dispose() }
  if ($script:CheckoutLock) { $script:CheckoutLock.Dispose() }
}
`

describe('findLockDrift', () => {
  it('accepts a script holding both scopes', () => {
    expect(findLockDrift(intact)).toEqual([])
  })

  // The original bug, and the one this guard exists for: it reads as a consistent simplification.
  it('refuses a checkout lock that exempts smoke', () => {
    const exempted = intact.replace(
      "$checkoutLockPath = Join-Path $repo '.checkout-lock'\ntry {",
      "$checkoutLockPath = Join-Path $repo '.checkout-lock'\nif (-not $smokeOnly) {\ntry {",
    )
    const drift = findLockDrift(exempted)
    expect(drift.some((f: string) => f.includes('exempts smoke from the one scope'))).toBe(true)
  })

  it('refuses losing the checkout lock entirely', () => {
    const drift = findLockDrift(
      intact.replace("$checkoutLockPath = Join-Path $repo '.checkout-lock'", ''),
    )
    expect(drift.some((f: string) => f.includes('checkout-scoped lock'))).toBe(true)
  })

  it('refuses losing the cross-worktree lock entirely', () => {
    const drift = findLockDrift(
      intact.replace("$lockPath = Join-Path $commonDir.Trim() '.check-lock'", ''),
    )
    expect(drift.some((f: string) => f.includes('common git directory'))).toBe(true)
  })

  // The opposite mistake, and worth failing too: over-locking costs the ability to smoke in one tree while
  // another gates, which is the reason the split is worth its complexity.
  it('refuses a cross-worktree lock that stopped exempting smoke', () => {
    const overLocked = intact.replace(
      "$lockPath = Join-Path $commonDir.Trim() '.check-lock'\nif (-not $smokeOnly) {",
      "$lockPath = Join-Path $commonDir.Trim() '.check-lock'\nif ($true) {",
    )
    const drift = findLockDrift(overLocked)
    expect(drift.some((f: string) => f.includes('no longer exempt for smoke'))).toBe(true)
  })

  it('refuses a handle that is taken and never released', () => {
    const leaked = intact.replace(
      'if ($script:CheckoutLock) { $script:CheckoutLock.Dispose() }',
      '',
    )
    const drift = findLockDrift(leaked)
    expect(drift.some((f: string) => f.includes('never disposed'))).toBe(true)
  })

  it('does not accept a comment in place of a lock', () => {
    const commentedOut = intact.replace(
      "$checkoutLockPath = Join-Path $repo '.checkout-lock'",
      "# $checkoutLockPath = Join-Path $repo '.checkout-lock'",
    )
    expect(findLockDrift(commentedOut).length).toBeGreaterThan(0)
  })
})

describe('the real scripts/check.ps1', () => {
  it('still holds both lock scopes', () => {
    const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..')
    const script = readFileSync(join(repoRoot, 'scripts', 'check.ps1'), 'utf8')
    expect(findLockDrift(script)).toEqual([])
  })
})
