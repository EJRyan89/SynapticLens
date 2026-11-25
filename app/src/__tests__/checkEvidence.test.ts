import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'
import { findEvidenceDrift } from '../../scripts/lib/check-evidence.mjs'

// `check.ps1`'s failure-evidence machinery only runs when something has already failed, so no green run
// exercises any of it. Removing it would leave every gate green and every future unreproducible failure
// undiagnosable — the position three backlog items spent weeks in. These cases are all about what must fail.

/** A check.ps1 with every mechanism intact, for mutating one piece at a time. */
const intact = `
function Invoke-Step {
  param([string]$Name, [scriptblock]$Command, [scriptblock]$OnFailure)
  & $Command 2>&1 | Tee-Object -FilePath $logPath -Append | Out-Host
}

function Invoke-Backend {
  Invoke-Step 'build-server shutdown' { dotnet build-server shutdown }
  Invoke-Step 'restore (locked)' { dotnet restore SynapticLens.slnx --locked-mode }
  Invoke-Step 'build (Release)' { dotnet build } -OnFailure { Show-ZeroFilledArtifacts }
  Invoke-Step 'test (with coverage)' {
    dotnet test
  } -OnFailure { Show-ZeroFilledArtifacts }
}

function Invoke-Frontend {
  Invoke-Step 'lint' { npm run lint }
}
`

describe('findEvidenceDrift', () => {
  it('accepts the script with every mechanism in place', () => {
    expect(findEvidenceDrift(intact)).toEqual([])
  })

  it('refuses a script that stopped writing a failing step to a file', () => {
    const drift = findEvidenceDrift(
      intact.replace(/\| Tee-Object -FilePath \$logPath -Append /, ''),
    )
    expect(drift).toHaveLength(1)
    expect(drift[0]).toContain('Tee-Object')
  })

  // The substitution that looks more thorough and is strictly worse. Measured 2026-09-22: `*>&1` turns every
  // Write-Host into an InformationRecord, so all 43 steps lose their colour and stdout/stderr interleave out
  // of order. A guard that only checked "something is captured" would wave it through.
  it('refuses `*>&1`, which captures more and reports worse', () => {
    const drift = findEvidenceDrift(intact.replace('& $Command 2>&1', '& $Command *>&1'))
    expect(drift.some((f: string) => f.includes('losing colour'))).toBe(true)
    expect(drift.some((f: string) => f.includes('2>&1'))).toBe(true)
  })

  it('refuses a backend group that inherits the last run’s MSBuild nodes', () => {
    const drift = findEvidenceDrift(
      intact.replace(
        "  Invoke-Step 'build-server shutdown' { dotnet build-server shutdown }\n",
        '',
      ),
    )
    expect(drift).toHaveLength(1)
    expect(drift[0]).toContain('build-server shutdown')
  })

  // Ordering is the whole point: a shutdown after the first check isolates nothing, and reads as correct.
  it('refuses a shutdown that happens after the group has already started', () => {
    const moved = `
function Invoke-Step {
  param([string]$Name, [scriptblock]$Command, [scriptblock]$OnFailure)
  & $Command 2>&1 | Tee-Object -FilePath $logPath -Append | Out-Host
}

function Invoke-Backend {
  Invoke-Step 'restore (locked)' { dotnet restore SynapticLens.slnx --locked-mode }
  Invoke-Step 'build-server shutdown' { dotnet build-server shutdown }
  Invoke-Step 'build (Release)' { dotnet build } -OnFailure { Show-ZeroFilledArtifacts }
  Invoke-Step 'test (with coverage)' { dotnet test } -OnFailure { Show-ZeroFilledArtifacts }
}
`
    const drift = findEvidenceDrift(moved)
    expect(drift).toHaveLength(1)
    expect(drift[0]).toContain('after its first check')
  })

  it('refuses a build or test step that lost its corrupted-artifact diagnosis', () => {
    const drift = findEvidenceDrift(
      intact.replace(
        "Invoke-Step 'build (Release)' { dotnet build } -OnFailure { Show-ZeroFilledArtifacts }",
        "Invoke-Step 'build (Release)' { dotnet build }",
      ),
    )
    expect(drift).toHaveLength(1)
    expect(drift[0]).toContain('build (Release)')
  })

  // A comment describing a mechanism is not the mechanism, and prose is where these decisions get explained
  // at length — so the reader strips comments before looking.
  it('does not accept a comment in place of the mechanism', () => {
    const commentedOut = intact.replace(
      "  Invoke-Step 'build-server shutdown' { dotnet build-server shutdown }",
      "  # Invoke-Step 'build-server shutdown' { dotnet build-server shutdown }",
    )
    expect(findEvidenceDrift(commentedOut)).toHaveLength(1)
  })
})

describe('the real scripts/check.ps1', () => {
  it('still keeps the evidence a failed run produces', () => {
    const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..')
    const script = readFileSync(join(repoRoot, 'scripts', 'check.ps1'), 'utf8')
    expect(findEvidenceDrift(script)).toEqual([])
  })
})
