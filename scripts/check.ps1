#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Run the repository's checks — the same ones CI runs.
.DESCRIPTION
  The source of truth for *what is checked*. The workflows call this rather than listing commands of their own,
  so a green run here means what it means in CI; check-workflow-parity.mjs fails the build if one ever adds a
  check that does not come through here.

  Default run is the gating set — backend, frontend, docs, parity, duplication, deadcode. The slower and
  scheduled groups are opt-in, because a check that takes twenty minutes is one nobody runs.

  Exit code is 0 only if every *gating* step passed. Advisory groups report findings without failing; the
  security group is advisory by policy, since a vulnerability is published by someone else about code that has
  not changed.
.PARAMETER Group
  Run exactly one group: backend, frontend, docs, parity, duplication, deadcode, security, mutation, secrets,
  codeql, smoke.
.PARAMETER Include
  Add groups to the default set, e.g. -Include security,mutation.
.PARAMETER All
  Run every group, including the slow ones.
.PARAMETER Since
  Scopes the mutation group to code changed since a committish, e.g. -Since origin/main. Mutation only; ignored
  by every other group. Answers "would a test have caught you breaking what you just wrote" rather than "how
  well is this library tested", which is a different question from the full run and not a cheaper version of it.
.PARAMETER ToolProbe
  Runs the mutation group over one designated file, to prove Stryker itself still builds a project, produces
  mutants, runs the suites against them and writes a parsable report. Mutation only; ignored by every other
  group, and refused alongside -Since. Asks "does the tool still work" rather than anything about the code,
  which is why its score gates nothing and its survivors are not reported.
.EXAMPLE
  ./scripts/check.ps1
  ./scripts/check.ps1 -Include security
  ./scripts/check.ps1 -Group backend
  ./scripts/check.ps1 -Group smoke
  ./scripts/check.ps1 -Group codeql
  ./scripts/check.ps1 -Group mutation -Since origin/main
  ./scripts/check.ps1 -Group mutation -ToolProbe
#>
[CmdletBinding()]
param(
  [ValidateSet('backend', 'frontend', 'docs', 'parity', 'duplication', 'deadcode', 'security', 'mutation', 'secrets', 'codeql', 'smoke')]
  [string]$Group,

  [ValidateSet('security', 'mutation', 'secrets', 'codeql', 'smoke')]
  [string[]]$Include = @(),

  [switch]$All,

  [string]$Since,

  [switch]$ToolProbe
)

# Native tools never throw — they only set $LASTEXITCODE — so every native call goes through Invoke-Step,
# which checks it explicitly. A runner that reports success while a step failed is worse than none.
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

# **Refused rather than ranked.** -Since asks whether a test would have caught what was just written; -ToolProbe
# asks whether Stryker still runs at all. Silently preferring one would make a run mean something other than what
# was asked for, which is the confusion the whole mutation section is built to prevent.
if ($ToolProbe -and $Since) {
  throw '-ToolProbe and -Since ask different questions and cannot be combined. Run one, then the other.'
}

# Decided here rather than beside the dispatch loop, because whether this run needs the lock depends on it.
$groups = if ($Group) { @($Group) }
elseif ($All) { @('backend', 'frontend', 'docs', 'parity', 'duplication', 'deadcode', 'security', 'secrets', 'codeql', 'mutation', 'smoke') }
else { @('backend', 'frontend', 'docs', 'parity', 'duplication', 'deadcode') + $Include }

# One run at a time, over two collisions with different scopes — which is why the lock is not a file beside
# this script.
#
# **Within a checkout**, the reporting steps write fixed paths in the repo root (inspectcode.sarif,
# jscpd-report/, gitleaks.sarif, TestResults/) and read their verdicts back out. The benign outcome is a
# deadlock; the dangerous one is a run passing on evidence the other wrote, which is invisible.
#
# **Across worktrees**, those paths are per-directory and so is InspectCode's *solution* cache — every store
# lives under %LOCALAPPDATA%\JetBrains\Transient\InspectCode\v<tool version>\, and the solution half is keyed
# by solution path (SolutionCaches\_SynapticLens.<hash>.NN), so each worktree gets its own. What they share is
# the **shell** cache beside it, ShellCaches\Shell, keyed by tool version alone. Each store is a LevelDB with
# its own Db\LOCK, the mechanism that once wedged for two hours. So the lock lives in the **common git
# directory**, which every worktree shares. A second clone evades it — these caches are per-user — and that
# limit is deliberate; the worktree model in `.claude/skills/orchestrate` is the case it is scoped for.
#
# An exclusive file handle rather than a PID file with a timeout: the OS drops it when the holder dies, so no
# staleness heuristic can be got wrong.
#
# **`smoke` is exempt from *that* lock and not from the checkout below**, which is the distinction the two
# scopes exist for. It shares none of the cross-worktree resources — no InspectCode, jscpd or gitleaks — and it
# does touch `CurrentUser\My`, but `app/smoke/fixtures/certificateLock.ts` serialises that at seconds'
# granularity rather than for the whole run. What it does share, with anything else in its own checkout, is
# `app/node_modules`: its packaging step runs `npm ci`, and **`npm ci` removes that directory before it
# repopulates** (package.ps1 says so in its own failure text). A frontend step that *launches* inside that
# window finds no tool at all, so several frontend steps fail together with `'tsc' is not recognized` and the
# like while every backend step passes, since backend reads none of it. docs/reference/commands.md, "The
# checkout lock, which every run takes", has the measurement.
#
# **The window is narrow, which is why this is rare and why the end-to-end overlap did not reproduce on
# demand** — only a step that starts mid-install is affected, since one already running holds what it loaded.
# Rare and confusing is the combination worth a lock: the first occurrence cost an investigation that could
# not even read the output.
$smokeOnly = $groups -and @($groups | Where-Object { $_ -ne 'smoke' }).Count -eq 0

# **The checkout lock: every run, including smoke.** Scoped to this working tree, so two worktrees are
# unaffected by each other — each has its own `app/node_modules`, `bin/`, `obj/` and report files, which is
# exactly what makes the cross-worktree exemption worth keeping.
$checkoutLockPath = Join-Path $repo '.checkout-lock'
try {
  $script:CheckoutLock = [System.IO.File]::Open(
    $checkoutLockPath, [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
}
catch {
  Write-Host 'Another check.ps1 run is already using this checkout. Wait for it to finish: runs here share' -ForegroundColor Red
  Write-Host 'app/node_modules, bin/, obj/ and the report files a run reads its own verdicts out of.' -ForegroundColor Red
  Write-Host "(Lock: $checkoutLockPath)" -ForegroundColor Red
  Write-Host '-Group smoke is not exempt from this one: its packaging step runs `npm ci`, which removes' -ForegroundColor Red
  Write-Host 'app/node_modules before repopulating it, and a frontend step starting in that window finds no' -ForegroundColor Red
  Write-Host 'tool. It is still exempt across worktrees — run it in another tree and both proceed.' -ForegroundColor Red
  exit 1
}

$commonDir = git -C $repo rev-parse --path-format=absolute --git-common-dir 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($commonDir)) {
  # No git available, or not a checkout at all (an exported tree). The checkout lock above still covers the
  # within-checkout collision, which is the one that can cross a verdict.
  $commonDir = $repo
}
$lockPath = Join-Path $commonDir.Trim() '.check-lock'
if (-not $smokeOnly) {
  try {
    $script:CheckLock = [System.IO.File]::Open(
      $lockPath, [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
  }
  catch {
    Write-Host 'Another check.ps1 run holds the cross-worktree lock. Wait for it to finish: runs in different' -ForegroundColor Red
    Write-Host "worktrees contend on InspectCode's per-user shell cache, which is keyed by tool version alone." -ForegroundColor Red
    Write-Host "(Lock: $lockPath)" -ForegroundColor Red
    Write-Host '(-Group smoke does not take this lock, so it can run now in a *different* worktree; two smoke' -ForegroundColor Red
    Write-Host ' runs still serialise on the certificate store, briefly, through their own mutex.)' -ForegroundColor Red
    exit 1
  }
}
# Runs on a normal end, on an uncaught throw, and on Ctrl+C — unlike a `finally`, which a hard stop skips.
# A refusal above exits before this is registered, and does not need it: the handle dies with the process,
# which is the whole reason it is a handle rather than a PID file.
$null = Register-EngineEvent -SourceIdentifier ([System.Management.Automation.PsEngineEvent]::Exiting) -Action {
  if ($script:CheckLock) { $script:CheckLock.Dispose() }
  if ($script:CheckoutLock) { $script:CheckoutLock.Dispose() }
}

$script:Results = [System.Collections.Generic.List[object]]::new()

# **A failed step keeps its output; a passing one leaves nothing.** Three separate investigations have died
# because the evidence was gone by the time anyone looked — two `dotnet format` crashes whose re-runs were
# clean, and six frontend steps that failed at once with the output truncated away. A re-run answers a
# different question than the failure did, so the capture has to happen on the run that failed.
#
# **`2>&1`, not `*>&1`**, and the difference is not cosmetic. Merging *every* stream drags `Write-Host` into
# the pipeline, where it arrives as an `InformationRecord`: every step loses its colour and stdout/stderr come
# out interleaved in the wrong order. Merging stderr alone captures both native streams, leaves the information
# stream going straight to the host, and preserves ordering. docs/reference/commands.md, "What a failed run
# leaves behind", has the measurement.
#
# **`Start-Transcript` is the rejected alternative**, and it fails at exactly this job: on Windows it records
# this script's own `Write-Host` lines and **none** of a native command's output — not stdout, not stderr,
# nothing from a process killed mid-write. For a gate whose steps are almost entirely `dotnet` and `npm`, that
# is a log of the commentary with the evidence missing.
$script:LogDir = Join-Path $repo 'check-logs'
Remove-Item $script:LogDir -Recurse -Force -ErrorAction Ignore

function Invoke-Step {
  param(
    [Parameter(Mandatory)][string]$Name,
    [Parameter(Mandatory)][scriptblock]$Command,
    [string]$WorkingDirectory = $repo,
    # Runs only when the step has failed, to turn a confusing failure into a named cause. Kept out of the step
    # itself deliberately: a diagnosis that runs on the happy path is a cost every run pays for a fault almost
    # no run has.
    [scriptblock]$OnFailure,
    # An advisory step reports its finding and does not fail the run — matching continue-on-error in CI.
    #
    # A *string*, not a switch, on purpose: marking a whole check unable to fail is the largest bypass this repo
    # has (it exempts the entire codebase, not one line), and coding-guidelines.md's Bypasses section requires
    # every bypass to carry a reason and, where one exists, the condition that would end it. Making the reason
    # the argument means the policy cannot be forgotten — there is no way to spell `-Advisory` without one.
    # The text is printed in the findings block and the CI step summary, so a reader sees *why* it cannot fail.
    [string]$Advisory
  )

  Write-Host ""
  Write-Host "==> $Name" -ForegroundColor Cyan
  # One file per step, named for the step, because a run fails several at once often enough that a single
  # shared log would interleave them. Invalid path characters out; the name is otherwise the step's own, so a
  # summary line and a file name can be matched by eye.
  $null = New-Item -ItemType Directory -Path $script:LogDir -Force
  $safe = ($Name -replace '[^A-Za-z0-9]+', '-').Trim('-')
  $logPath = Join-Path $script:LogDir "$safe.log"
  # The header goes in the file rather than only on screen: a log read days later, out of an artifact, has to
  # say what it is a log *of*.
  "=== $Name ===" | Set-Content -Path $logPath -Encoding utf8

  Push-Location $WorkingDirectory
  try {
    $global:LASTEXITCODE = 0
    & $Command 2>&1 | Tee-Object -FilePath $logPath -Append | Out-Host
    $code = $LASTEXITCODE
  }
  catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    # A thrown step never reached the pipeline, so its reason exists only here.
    Add-Content -Path $logPath -Value $_.Exception.Message -Encoding utf8
    $code = 1
  }
  finally { Pop-Location }

  $isAdvisory = -not [string]::IsNullOrWhiteSpace($Advisory)
  $status = if ($code -eq 0) { 'pass' } elseif ($isAdvisory) { 'findings' } else { 'FAIL' }

  if ($status -eq 'FAIL') {
    Add-Content -Path $logPath -Value "=== exit $code ===" -Encoding utf8
    if ($OnFailure) {
      # The diagnosis is the half most worth keeping, so it goes to the log *and* to the console in a colour
      # that survives a wall of build output. It returns lines rather than printing them for exactly this
      # reason — see Show-ZeroFilledArtifacts.
      $diagnosis = @(& $OnFailure 2>&1)
      if ($diagnosis.Count -gt 0) {
        Write-Host ''
        foreach ($line in $diagnosis) { Write-Host "    $line" -ForegroundColor Yellow }
        Add-Content -Path $logPath -Value (@('') + $diagnosis) -Encoding utf8
      }
    }
    # **The capture is itself a check whose evidence it produces**, so it says when it produced none rather
    # than leaving a reader to assume the step was quiet. code-review.md states the general rule.
    $kept = Test-Path $logPath
    if (-not $kept -or (Get-Item $logPath).Length -eq 0) {
      Write-Host "    (no output captured for this step — the log at $logPath is missing or empty)" -ForegroundColor Yellow
    }
    else {
      Write-Host "    output kept at $logPath" -ForegroundColor Yellow
    }
  }
  else {
    # A green run leaves nothing behind. The directory is removed with the last file, in Invoke-Summary.
    Remove-Item $logPath -Force -ErrorAction Ignore
  }
  $script:Results.Add([pscustomobject]@{
      Step   = $Name
      Status = $status
      Gating = -not $isAdvisory
      Reason = $Advisory
      Code   = $code
    })
  if ($status -eq 'FAIL') { Write-Host "    FAILED (exit $code)" -ForegroundColor Red }
}

# **What an interrupted run leaves behind, named instead of guessed at.** NTFS can leave a file zero-filled
# when a build is killed mid-write: `SynapticLens.Hl7.Core.dll` began `00 00 00 00` where a PE header's `4d 5a`
# belongs. The next run then fails `build (Release)`, `test` and `coverage` with `MSB4018: The
# "DefineStaticWebAssets" task failed unexpectedly` / `'0x00' is an invalid start of a value`, naming a project
# the branch never touched — a message that reads as a compile error, which is why diagnosing it once cost two
# full gate runs.
#
# Runs **only after a build or test step has already failed**, so the happy path pays nothing: catching this
# up front would mean opening every artifact in the tree on every run, against a fault that needs a killed
# build to occur at all.
function Show-ZeroFilledArtifacts {
  $roots = @('src', 'tests' | ForEach-Object { Join-Path $repo $_ }) | Where-Object { Test-Path $_ }
  if (-not $roots) { return }

  $corrupt = [System.Collections.Generic.List[string]]::new()
  $files = Get-ChildItem -Path $roots -Recurse -File -Include *.dll, *.exe, *.json -ErrorAction Ignore |
    Where-Object { $_.FullName -match '[\\/](bin|obj)[\\/]' -and $_.Length -gt 0 }
  foreach ($file in $files) {
    try {
      $head = [byte[]]::new(4)
      $stream = [System.IO.File]::OpenRead($file.FullName)
      try { $read = $stream.Read($head, 0, 4) } finally { $stream.Dispose() }
      if ($read -lt 1) { continue }
      # A PE image starts `4d 5a` ("MZ"); JSON starts with whitespace or a printable character. Neither can
      # legitimately begin with a NUL, so one test covers both and cannot accuse a healthy file.
      if ($head[0] -eq 0) { $corrupt.Add($file.FullName.Substring($repo.Length + 1)) }
    }
    catch {
      # A file being written by something else is not evidence of corruption, and this runs on a failed run
      # where an orphaned build may still hold handles.
      continue
    }
  }

  if ($corrupt.Count -eq 0) { return }
  # **Emitted as output, not written with Write-Host**, so the capture keeps it: `Invoke-Step` merges stderr
  # into the pipeline and leaves the information stream alone, which means a `Write-Host` diagnosis would print
  # to the console and be absent from the log — missing from exactly the artifact someone reads a week later.
  # The caller colours it.
  #
  # The wording is the copy somebody acts on, so it carries the cause and the remedy rather than the symptom.
  # code-review.md has the general rule, and this script's own lock message is its precedent.
  "$($corrupt.Count) build artifact(s) are zero-filled, which is what an interrupted run leaves behind:"
  foreach ($path in $corrupt | Select-Object -First 10) { "  $path" }
  if ($corrupt.Count -gt 10) { "  ... and $($corrupt.Count - 10) more" }
  'This is corruption on disk rather than a compile error, whatever the message above says.'
  'Delete bin/ and obj/ under src/ and tests/ in this checkout, then run again.'
}

function Add-Note {
  param([string]$Name, [string]$Status)
  $script:Results.Add([pscustomobject]@{ Step = $Name; Status = $Status; Gating = $false; Code = 0 })
}

# --- Groups ---------------------------------------------------------------------------------------------------

function Invoke-Backend {
  # **Every run starts from an empty MSBuild node pool, so it never builds through another checkout's nodes.** A
  # run leaves ~17 `nodeReuse` processes alive when it exits, and they outlive it by design — they hold live
  # handles on generated `obj/` content, across a worktree boundary, minutes after the run that made them has
  # gone. Those handles are also what makes `git worktree remove` refuse.
  #
  # **A format step crashing with `0xC0000005` on a clean diff is not this pool.** The crashes that once made it
  # the suspect each fell on a day of fatal hardware errors on the machine; docs/reference/commands.md, "A format
  # step that fails on a branch with no C# changes", has the dates and where to look first.
  #
  # **It costs a small fraction of the backend run.** **Unconditional rather than a switch**, because a switch
  # is only passed by someone who already suspects the pool, and a stale pool fails nothing visibly. In CI it
  # costs nothing: every job starts on a fresh runner.
  # docs/reference/commands.md, "The MSBuild node pool is emptied before every backend run", has the figures.
  Invoke-Step 'build-server shutdown' { dotnet build-server shutdown }
  # **`--locked-mode`, so a restore proves the graph rather than resolving it.** Central Package Management
  # already pins direct versions; the lock files pin what those drag in, so the packages a build consumes are
  # the packages that were reviewed. Without it a transitive dependency can change between two restores of an
  # identical tree, which on a tool whose builds are the evidence behind a conformance claim is the wrong kind
  # of quiet.
  #
  # It fails rather than adapts, and that is the point — the same bargain as the `openapi.json is up to date`
  # step below. After changing a version, run `dotnet restore SynapticLens.slnx --force-evaluate` to regenerate
  # the lock files and commit them; NU1004 names the package and the exact change, so the fix is readable from
  # the failure.
  #
  # **It verifies the resolved package graph, and a `"type": "Project"` entry's `dependencies` map is not part
  # of it** — that map is an annotation describing what a referenced project depends on, and it is inert.
  # Verified against a real test project: an annotation naming a package that exists on no feed restores clean,
  # while deleting one real Transitive *package* entry fails NU1101. So a stale
  # annotation cannot mask a change — every change to what actually resolves lands on a package entry, and
  # those are checked. The failure mode it does have is an over-stated graph: a package a project reference has
  # stopped using stays pinned, and stays in the dependency scan's reading, until someone regenerates with
  # `--force-evaluate`. That is untidy rather than unsafe, which is why nothing gates on it.
  Invoke-Step 'restore (locked)' { dotnet restore SynapticLens.slnx --locked-mode }
  Invoke-Step 'build (Release)' { dotnet build SynapticLens.slnx -c Release --no-restore --nologo } -OnFailure { Show-ZeroFilledArtifacts }
  # The build regenerates openapi.json. If it now differs from what is committed, the REST surface changed
  # without the contract being updated. Identical to CI on purpose: a local variant would be the very drift this
  # script exists to prevent.
  Invoke-Step 'openapi.json is up to date' {
    git diff --exit-code -- openapi.json
    if ($LASTEXITCODE -ne 0) {
      Write-Host 'openapi.json is stale — commit the regenerated contract.' -ForegroundColor Red
    }
  }
  # **TestResults is cleared first, and that is load-bearing.** `--collect` writes a new GUID directory per run
  # and never removes the old ones; this checkout had accumulated 1,971 reports going back weeks. Merging a
  # directory that still holds them would measure history rather than this commit, and would do it silently.
  # **A `.trx` is written too, because an intermittent failure is gone by the time anyone re-runs it.** The
  # console summary names the test and drops the message; the `.trx` keeps both until the next run clears it.
  Invoke-Step 'test (with coverage)' {
    Remove-Item (Join-Path $repo 'TestResults') -Recurse -Force -ErrorAction Ignore
    dotnet test SynapticLens.slnx -c Release --no-build --collect:"XPlat Code Coverage" --results-directory TestResults --logger trx --nologo
  } -OnFailure { Show-ZeroFilledArtifacts }

  # **Gate the merged report, never a raw one.** `--collect` writes one report per test project, each covering
  # every assembly that project loaded, so the nine double-count shared code and read far low. Lines and
  # branches only — Cobertura carries no reliable equivalent of the frontend's other two.
  Invoke-Step 'coverage (merged, gated)' {
    # **These two numbers are the backend coverage policy and are stated only here**, the same rule the
    # frontend's four follow in app/vite.config.js. Two homes rather than one because each is the file its own
    # runner reads. Set about two points under the measured union, so a refactor that moves a branch does not
    # fail a build for no defect.
    $lineFloor = 63
    $branchFloor = 72

    dotnet tool restore | Out-Null
    dotnet reportgenerator -reports:'TestResults/**/coverage.cobertura.xml' -targetdir:'TestResults/merged' -reporttypes:Cobertura -verbosity:Warning | Out-Null
    [xml]$merged = Get-Content (Join-Path $repo 'TestResults/merged/Cobertura.xml')
    $linePct = [math]::Round([double]$merged.coverage.'line-rate' * 100, 2)
    $branchPct = [math]::Round([double]$merged.coverage.'branch-rate' * 100, 2)
    Write-Host "    lines $linePct% (floor $lineFloor%), branches $branchPct% (floor $branchFloor%)"
    if ($linePct -lt $lineFloor) { throw "Line coverage $linePct% is below the $lineFloor% floor." }
    if ($branchPct -lt $branchFloor) { throw "Branch coverage $branchPct% is below the $branchFloor% floor." }
  }
  Invoke-Step 'format: style' { dotnet format style SynapticLens.slnx --verify-no-changes --severity warn --no-restore }
  Invoke-Step 'format: whitespace' { dotnet format whitespace SynapticLens.slnx --verify-no-changes --no-restore }
  # Every language, not just C#. `[SuppressMessage]` is already banned at build time by RS0030, but no analyzer
  # can see a *comment* directive, and there is no C#-specific reason for the rule — a local, invisible,
  # uncountable suppression is the same problem in TypeScript. See coding-guidelines.md, Bypasses.
  #
  # It lives in the backend group only because it is a text grep needing no toolchain, and that job already has
  # the whole tree checked out. Nothing about it is backend-specific.
  Invoke-Step 'no in-source suppressions (all languages)' {
    # Separator class covers both platforms: this script runs on Windows locally and on ubuntu in CI.
    $cs = Get-ChildItem -Recurse -Include *.cs -Path src, tests |
      Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
    $web = Get-ChildItem -Recurse -Include *.ts, *.tsx, *.js, *.jsx, *.mjs, *.cjs -Path app |
      Where-Object { $_.FullName -notmatch '[\\/](node_modules|dist|coverage|test-results|playwright-report|release)[\\/]' }
    $files = @($cs) + @($web) | Select-Object -ExpandProperty FullName

    # `eslint-disable` covers the block, line and next-line forms. `@ts-expect-error` is banned alongside
    # `@ts-ignore` despite being self-policing: it is still a per-instance escape that no list records.
    #
    # The scan is source only, and must stay that way: `docs/guidelines/coding-guidelines.md` spells out every
    # directive below in order to ban them, and this script holds them as a literal. Widening the paths to the
    # repo root would fail the gate on the documentation *of* the gate.
    $pattern = '#pragma warning disable|eslint-disable|@ts-ignore|@ts-expect-error|jscpd:ignore'
    $hits = if ($files) { Select-String -Path $files -Pattern $pattern -ErrorAction SilentlyContinue }
    if ($hits) {
      $hits | ForEach-Object { Write-Host "  $($_.Path):$($_.LineNumber)" -ForegroundColor Red }
      Write-Host 'In-source suppressions are not allowed in any language — fix the root cause, or add a' -ForegroundColor Red
      Write-Host 'config-level exception with its reason (coding-guidelines.md, Bypasses).' -ForegroundColor Red
      $global:LASTEXITCODE = 1
    }
  }
}

# Everything a Markdown-only change can break, and nothing else — because this is the one group a
# documentation-only pull request runs. `ci.yml` skips Backend Checks and Frontend Checks in that case, so a
# doc check left in either of those is a check that stops running on exactly the changes it exists for.
# `app/scripts/check-docs-scope.mjs` (the parity group) holds both halves of that bargain: something still
# invokes this group, and this group still holds these two steps.
#
# **A step belongs to the group whose subject it validates, not to the one whose toolchain it borrows.** Both
# of these are text greps needing no build, which is why they sat in `backend` and `frontend`; what they read
# is prose, which is why they are here. Its neighbour in the backend group — the all-languages suppression
# grep — stays there, because it scans source extensions and no prose change can reach it.
function Invoke-Docs {
  $app = Join-Path $repo 'app'
  # `docs:check` needs node_modules: check-ai-config.mjs parses skill frontmatter with `yaml`, and folded
  # scalars are not something to hand-roll. Conditional rather than the frontend group's unconditional
  # `npm ci`, and for the same reason as the dead-code group's: that job exists to verify a clean install,
  # this one does not, and wiping a working tree's node_modules on every local run is the kind of cost that
  # stops people running it. Gating, not advisory — a failed install is not a finding.
  if (-not (Test-Path (Join-Path $app 'node_modules'))) {
    Invoke-Step 'npm ci' { npm ci } -WorkingDirectory $app
  }

  # The checks over prose: every path a Markdown file cites resolves, the analyzer-rule tags match
  # .editorconfig, CONTRIBUTING.md §6's gate inventory matches this script, the documented mutation floors match
  # their configs, the Codex skill adapters match their canonical Claude originals, rejected.md's quotes still
  # match, no code comment narrates history, no file cites an issue or pull request, no undeclared file holds a NUL
  # byte, and nothing records how long a run took. `app/package.json`'s `docs:check` is the list.
  Invoke-Step 'docs:check' { npm run docs:check } -WorkingDirectory $app

  # A worktree has no node_modules until `npm ci`, and a bare `npx` answers a missing dependency by fetching
  # from the registry rather than failing — so a skill runs a *different* version than the repo pins, in the
  # checkout most likely to run it. The quiet case is a fetched Prettier major reformatting every file it is
  # handed, which CI then rejects.
  #
  # Scoped to both skill trees and to `scripts/`. The skills are procedures run step by step in a fresh
  # worktree; `scripts/` is what CI itself runs, where a fetched version makes the gate measure something other
  # than what the repo pins — and prices the run by the registry, so one unchanged commit can take seconds or
  # minutes (docs/guidelines/code-review.md has the spread). CLAUDE.md's command list is hub reference and
  # stays out; widening to it is a deliberate decision, not a gap. `.agents/skills` is in even though nothing
  # there carries one today — two gates disagreeing about what counts as a skill is the drift worth avoiding.
  #
  # The documentation of this rule sits inside the scanned paths, and so does the script enforcing it, so the
  # rule is written to satisfy itself: every mention here — this comment, the failure message, and the line
  # planted below — writes `npx` with nothing but a backtick after it.
  $barePattern = 'npx\s+(?!--no-install\b)\S'

  # Planted rather than asserted, the same way `secret scan self-check` plants a credential: a pattern matching
  # nothing reports a clean tree, which is indistinguishable from a tree with nothing to find — and this one is
  # a negative lookahead, where a typo inside the group silently accepts everything. Both directions are checked,
  # because a pattern that flagged a compliant call would be fixed by weakening it back to the first failure.
  # The offending line is composed at run time, since this file is now one of the files the grep reads.
  Invoke-Step 'npx --no-install self-check' {
    if (('np' + 'x prettier --write .') -notmatch $barePattern) {
      Write-Host 'The pattern missed a bare call, so the grep below cannot fail on the thing it exists for.' -ForegroundColor Red
      $global:LASTEXITCODE = 1
      return
    }
    if ('npx --no-install prettier --write .' -match $barePattern) {
      Write-Host 'The pattern flags a correctly pinned call, so the grep below fails on compliant files.' -ForegroundColor Red
      $global:LASTEXITCODE = 1
    }
  }

  Invoke-Step 'skills and scripts call npx --no-install' {
    $scanned = Get-ChildItem -Recurse -Include *.md, *.ps1 -Path .claude/skills, .agents/skills, scripts
    $bare = if ($scanned) { $scanned | Select-String -Pattern $barePattern }
    if ($bare) {
      $bare | ForEach-Object { Write-Host "  $($_.Path):$($_.LineNumber)" -ForegroundColor Red }
      Write-Host 'Write `npx` as `npx --no-install` — a bare call silently downloads a different' -ForegroundColor Red
      Write-Host 'version when node_modules is absent, which is the normal state of a new worktree.' -ForegroundColor Red
      $global:LASTEXITCODE = 1
    }
  }
}

function Invoke-Frontend {
  $app = Join-Path $repo 'app'
  Invoke-Step 'npm ci' { npm ci } -WorkingDirectory $app
  Invoke-Step 'lint' { npm run lint } -WorkingDirectory $app
  # Prettier formats Markdown too, so this step owns `app/**/*.md` — which is why a change to one of those is
  # deliberately not documentation-only (see app/scripts/lib/changed-scope.mjs).
  Invoke-Step 'format:check' { npm run format:check } -WorkingDirectory $app
  Invoke-Step 'i18n:check' { npm run i18n:check } -WorkingDirectory $app
  # The frontend half of the contract gate, and it composes with the backend's rather than repeating it:
  # `openapi.json is up to date` proves the contract still matches the code, this proves the generated types
  # still match the contract, and only together do they say schema.d.ts matches the code. Neither implies the
  # other, and `typecheck` cannot see the gap between them — a stale schema.d.ts is internally consistent and
  # simply wrong, which is why it sits immediately above the step it would otherwise sail through.
  #
  # It runs here rather than in the backend group because the two are separate jobs in CI and this half only
  # needs the *committed* openapi.json, not a build to regenerate it.
  #
  # **The file is removed first, so the check cannot pass by not running.** Regenerating in place and diffing
  # would compare the committed file against itself, and report clean forever, if api:types were ever repointed
  # or broken — the silent-pass shape Assert-DiffMutantsWereSelected exists for in the mutation group. Missing
  # is also a diff, so the removal alone would fail the step; the explicit branch is there to say *why* rather
  # than to report a deletion, and to put the file back.
  Invoke-Step 'schema.d.ts is up to date' {
    $schema = 'src/api/schema.d.ts'
    Remove-Item $schema -ErrorAction Ignore
    npm run api:types
    # Both exit codes are checked, and that is not belt-and-braces: Invoke-Step reads $LASTEXITCODE once, after
    # the whole scriptblock, so a generator that failed followed by a clean `git diff` would report `pass`.
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $schema)) {
      git checkout -- $schema
      Write-Host 'api:types produced no schema.d.ts — the contract types could not be regenerated.' -ForegroundColor Red
      $global:LASTEXITCODE = 1
      return
    }
    git diff --exit-code -- $schema
    if ($LASTEXITCODE -ne 0) {
      Write-Host 'schema.d.ts is stale — commit the regenerated types (npm run api:types).' -ForegroundColor Red
    }
  } -WorkingDirectory $app
  Invoke-Step 'typecheck' { npm run typecheck } -WorkingDirectory $app
  # Instrumented rather than plain `npm test`: one suite run produces both the pass/fail and the coverage
  # verdict, where a separate `Code Coverage` job ran the whole suite a second time. Thresholds are in
  # app/vite.config.js and stated nowhere else.
  Invoke-Step 'test (with coverage)' { npm run test:coverage } -WorkingDirectory $app
  Invoke-Step 'build' { npm run build } -WorkingDirectory $app
}

function Invoke-Parity {
  Invoke-Step 'workflow parity' { npm run workflows:check } -WorkingDirectory (Join-Path $repo 'app')
}

function Invoke-DeadCode {
  $app = Join-Path $repo 'app'
  # The knip step below is npm-based, and unlike the frontend group this one does not otherwise install —
  # in CI it runs as its own job from a bare checkout, where every `npm run` would fail on a missing binary.
  # Conditional rather than the frontend group's unconditional `npm ci`: that job exists to verify a clean
  # install, this one does not, and wiping a working tree's node_modules on every local advisory pass is the kind
  # of cost that stops people running it. Gating, not advisory — a failed install is not a finding.
  if (-not (Test-Path (Join-Path $app 'node_modules'))) {
    Invoke-Step 'npm ci' { npm ci } -WorkingDirectory $app
  }

  # Promoted out of advisory once both could hold at zero - the same path jsx-a11y and jscpd took, and the
  # criterion coding-guidelines.md names for it. Grouped by concern rather than by language: knip covers
  # app/, InspectCode covers the solution, and "dead code, gated at zero" is one thing to know rather than
  # two. Its own group (and CI job) rather than folded into backend so it runs in parallel there - the honest
  # cost is local, where InspectCode is the slowest step of a routine run.
  Invoke-Step 'dead code (InspectCode)' {
    dotnet tool restore | Out-Null
    # Build output is generated, never source. Excluding it matches what .jscpd.json already does, and rules out
    # the tool inspecting its own products — which is how a corrupted Debug artifact once produced a dozen
    # phantom XML "errors" at ERROR severity here.
    dotnet jb inspectcode SynapticLens.slnx --output=inspectcode.sarif --severity=WARNING --exclude="**/bin/**;**/obj/**"
    if ($LASTEXITCODE -ne 0) {
      Write-Host 'InspectCode itself failed — the report below (if any) is incomplete.' -ForegroundColor Red
      return
    }
    if (-not (Test-Path inspectcode.sarif)) {
      Write-Host 'InspectCode produced no report.' -ForegroundColor Red
      $global:LASTEXITCODE = 1
      return
    }
    # `results` is optional in SARIF, and @($null).Count is 1 in PowerShell — so the obvious one-liner reports a
    # phantom finding on a clean run. Check for null before counting.
    $results = (Get-Content inspectcode.sarif -Raw | ConvertFrom-Json).runs[0].results
    $found = if ($null -eq $results) { 0 } else { @($results).Count }
    if ($found -gt 0) {
      Write-Host "$found InspectCode finding(s) - see inspectcode.sarif" -ForegroundColor Yellow
      $global:LASTEXITCODE = 1
    }
  }
  # The frontend counterpart to InspectCode: unused files, exports and dependencies across app/src, electron/ and
  # scripts/. It was advisory on the argument that an export nothing imports *yet* is a normal mid-feature
  # state — true while writing a feature, but it held at zero through several of them, and an unimported export
  # that survives a commit is dead code rather than work in progress. Configuration and its named exceptions,
  # each with a reason, live in app/knip.jsonc.
  Invoke-Step 'dead code (knip)' { npm run knip } -WorkingDirectory $app
}

# Every step here reports; none of them block. A security finding is published by someone else, at a time of
# their choosing, about code that has not changed — so letting one fail the pipeline means an upstream event can
# turn the tree red overnight with nothing to revert. That is the same reasoning that put NU1901-NU1904 in
# WarningsNotAsErrors, and leaving these gating contradicted it: the identical vulnerable package was a warning
# at build time and a hard failure in the pipeline. Findings are listed at the end of the run for triage.
function Invoke-Security {
  Invoke-Step 'NuGet vulnerable packages' {
    $out = dotnet list SynapticLens.slnx package --vulnerable --include-transitive 2>&1 | Tee-Object -Variable lines
    $out | Out-Host
    if ($lines -match 'has the following vulnerable') {
      Write-Host 'Vulnerable NuGet packages found — triage, do not ignore.' -ForegroundColor Yellow
      $global:LASTEXITCODE = 1
    }
  } -Advisory 'a vulnerability is published by someone else about code that has not changed, so blocking would stop unrelated work. Permanent by policy - triage is the intended response, matching NU1901-NU1904 staying WarningsNotAsErrors so an advisory cannot make the tree uncompilable mid-fix.'
  Invoke-Step 'NuGet deprecated packages' { dotnet list SynapticLens.slnx package --deprecated } -Advisory 'deprecation is an upstream decision about unchanged code. Permanent by policy - the response is to plan a replacement, not to stop work.'
  # Split so the report says which findings reach a user and which are only build tooling — the triage question.
  # See coding-guidelines.md for the brace-expansion case that makes the dev half permanently non-empty.
  Invoke-Step 'npm audit (shipped)' { npm audit --omit=dev --audit-level=high } -WorkingDirectory (Join-Path $repo 'app') -Advisory 'a published advisory about a shipped dependency we have not changed. Permanent by policy - triaged by bumping or pinning, never by blocking unrelated work.'
  Invoke-Step 'npm audit (build tooling)' { npm audit } -WorkingDirectory (Join-Path $repo 'app') -Advisory 'build-time only, so it reaches no user, and the brace-expansion case documented in coding-guidelines.md keeps this half permanently non-empty. Permanent by policy.'
}

# The one security check that *blocks*, and deliberately the exception to the rule above: a leaked credential
# is something this repo committed rather than an upstream event, it does not resolve itself, and the
# remediation clock starts when it lands.
#
# **Working tree, not history**, and settled: **squash is the only merge method here**, so every commit on
# `main` carries the final tree of a pull request — exactly the tree this already read before it merged.
# design.md has the one-off scan of history and the limit this accepts.
#
# Narrowing a gate buys two failure modes that both print as a clean scan — a config that replaces the ruleset
# instead of extending it, and a pattern that excludes nothing — so the self-check below plants a credential
# rather than trusting either. The config is named explicitly, so a missing file stops the run instead of
# quietly reverting to an unscoped scan.
function Invoke-Secrets {
  if (-not (Get-Command gitleaks -ErrorAction SilentlyContinue)) {
    # Loud on purpose: this one blocks, so a silent skip would hand out false assurance. CI always has it.
    Write-Host 'gitleaks is not installed — the secret scan did NOT run locally. CI still runs it.' -ForegroundColor Yellow
    Add-Note 'secret scan (gitleaks)' 'SKIPPED - not installed'
    return
  }

  Invoke-Step 'secret scan self-check' {
    $config = Join-Path $repo '.gitleaks.toml'
    $sandbox = Join-Path ([System.IO.Path]::GetTempPath()) "gitleaks-selfcheck-$([guid]::NewGuid())"

    # Composed at run time rather than written out, because the scan below reads this file: a literal would be a
    # finding in the gate's own source. The shape is what gitleaks' `github-pat` rule looks for.
    $planted = 'token: ' + 'ghp_' + 'R2vK8mQ4xT1nB7cW5jL0dY6aZ3sH9pF2gN4e'

    # Judged by the report rather than by the exit code, which gitleaks also uses for a failure to start — "the
    # config was rejected" must not be able to read as "the rules fired". A directory target, because that is
    # what the real scan passes.
    # -FromInside scans `.` from within the directory, as the real scan does from the repository root — which is
    # what a pattern anchored at the scan root is matched against.
    function Measure-Findings {
      param([string]$Directory, [switch]$FromInside)
      $report = Join-Path $sandbox "$([guid]::NewGuid()).json"
      if ($FromInside) {
        Push-Location $Directory
        try { gitleaks dir . --config $config --report-format json --report-path $report --no-banner --log-level error | Out-Null }
        finally { Pop-Location }
      }
      else {
        gitleaks dir $Directory --config $config --report-format json --report-path $report --no-banner --log-level error | Out-Null
      }
      if (-not (Test-Path $report)) { return -1 }
      $raw = (Get-Content $report -Raw).Trim()
      if (-not $raw) { return -1 }
      return @($raw | ConvertFrom-Json).Count
    }

    try {
      New-Item -ItemType Directory -Path (Join-Path $sandbox 'scanned') -Force | Out-Null
      New-Item -ItemType Directory -Path (Join-Path $sandbox 'excluded/TestResults') -Force | Out-Null
      Set-Content -Path (Join-Path $sandbox 'scanned/planted.txt') -Value $planted
      Set-Content -Path (Join-Path $sandbox 'excluded/TestResults/planted.txt') -Value $planted

      # 1. The default ruleset still loads. A config without `[extend] useDefault = true` replaces the rules
      #    instead of extending them, and a scan holding no rules reports a clean tree — a gate that cannot fail,
      #    reported identically to one with nothing to find.
      if ((Measure-Findings (Join-Path $sandbox 'scanned')) -lt 1) {
        Write-Host 'A planted credential went unreported — the scan is not loading its rules.' -ForegroundColor Red
        Write-Host 'Check `[extend] useDefault = true` in .gitleaks.toml: without it the config replaces the' -ForegroundColor Red
        Write-Host 'default ruleset rather than extending it, leaving nothing to match.' -ForegroundColor Red
        $global:LASTEXITCODE = 1
        return
      }

      # 2. The exclusions actually take effect. A typo, or a `paths` key that ended up under the wrong table,
      #    excludes nothing and reports exactly like a clean scan. TestResults deliberately, not node_modules:
      #    gitleaks' own default allowlist already covers the latter, so a plant there would pass this whether
      #    or not the config below was read at all — which is how this assertion first passed while vacuous.
      if ((Measure-Findings (Join-Path $sandbox 'excluded')) -ne 0) {
        Write-Host 'A path .gitleaks.toml excludes was scanned anyway — its patterns are not matching.' -ForegroundColor Red
        $global:LASTEXITCODE = 1
        return
      }

      #    The nested-worktree exclusion, from both sides: a hub's scan skips a tree under .claude/worktrees/ and
      #    still reads its own files, while a tree's scan of itself is whole although its path holds that segment.
      #    A credential is planted on each side, so "1" is the only count that says the anchor sits where it must.
      $hubScan = Join-Path $sandbox 'hub'
      $treeScan = Join-Path $hubScan '.claude/worktrees/feat-x'
      New-Item -ItemType Directory -Path (Join-Path $treeScan 'src') -Force | Out-Null
      New-Item -ItemType Directory -Path (Join-Path $hubScan 'src') -Force | Out-Null
      Set-Content -Path (Join-Path $hubScan 'src/planted.txt') -Value $planted
      Set-Content -Path (Join-Path $treeScan 'src/planted.txt') -Value $planted
      if ((Measure-Findings $hubScan -FromInside) -ne 1) {
        Write-Host 'Scanning a hub did not report exactly its own planted credential — the .claude/worktrees exclusion' -ForegroundColor Red
        Write-Host 'in .gitleaks.toml either reads the nested tree or hides the hub as well.' -ForegroundColor Red
        $global:LASTEXITCODE = 1
        return
      }
      if ((Measure-Findings $treeScan -FromInside) -ne 1) {
        Write-Host 'A worktree nested under .claude/worktrees did not find the credential in its own files — the' -ForegroundColor Red
        Write-Host 'exclusion is matching the location of the scan rather than paths inside it.' -ForegroundColor Red
        $global:LASTEXITCODE = 1
        return
      }

      # 3. The exclusions are scoping rather than a bypass: no *tracked* file is covered by one. CI scans a clean
      #    checkout, so a pattern reaching a tracked file would hide a finding CI would report — the opposite of
      #    the point. Matched against native absolute paths, which also catches the checkout whose own location
      #    carries an excluded name: a clone under a directory called dist would otherwise scan nothing, silently.
      #    This is what obliges the patterns to spell the separator as [\\/] — here they are read by .NET regex
      #    rather than by gitleaks, and against `\` on Windows.
      $patterns = [regex]::Matches((Get-Content $config -Raw), "'''(.*?)'''") | ForEach-Object { $_.Groups[1].Value }
      $separator = [System.IO.Path]::DirectorySeparatorChar
      $tracked = git ls-files
      if (-not $tracked) {
        # Nothing tracked is not a state this repository can be in, so it means git could not answer — and an
        # assertion over an empty list passes for free, which is the shape this whole step exists to refuse.
        Write-Host 'Could not list tracked files, so the exclusions could not be checked against them.' -ForegroundColor Red
        $global:LASTEXITCODE = 1
        return
      }
      $covered = foreach ($pattern in $patterns) {
        $tracked |
          Where-Object { (Join-Path $repo ($_ -replace '/', $separator)) -match $pattern } |
          ForEach-Object { "$_  (matched by $pattern)" }
      }
      if ($covered) {
        $covered | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
        Write-Host 'An exclusion in .gitleaks.toml covers a tracked file. Exclusions are for generated output' -ForegroundColor Red
        Write-Host 'only: anything committed is scanned by CI and has to be scanned here too.' -ForegroundColor Red
        $global:LASTEXITCODE = 1
        return
      }

      # Every assertion passed. Said explicitly because the step's verdict is the reports it read, not the exit
      # code of whichever native call happened to run last — and one of them exits non-zero *because* it worked.
      $global:LASTEXITCODE = 0
    }
    finally { Remove-Item $sandbox -Recurse -Force -ErrorAction SilentlyContinue }
  }

  Invoke-Step 'secret scan (gitleaks)' {
    gitleaks dir . --config .gitleaks.toml --report-format sarif --report-path gitleaks.sarif
  }
}

# **CodeQL's data-flow analysis, the one check here that follows untrusted input to where it lands** — a frame
# read off a socket or an HTTP request reaching a file path, a process, a query. Everything else in this script
# asks about the code's shape or its dependencies; this asks what the code does with what it is sent.
#
# **The step fails only when the analysis cannot run**, never on a result. A result is uploaded to code scanning
# by monitoring.yml and triaged on the repository's Security tab, where it has an owner and a state; failing on
# one would turn a weekly run red over a finding that already has a home, which is how a scheduled run stops
# being read. Locally the counts are printed after each language, and the SARIF stays in the repo root, ignored
# like the others.
#
# **The CLI comes from `CODEQL_CLI`, then PATH.** The workflow sets the variable from `setup-codeql`, so the
# version follows the pinned action rather than whatever a runner image carries. A missing CLI is a loud skip
# locally, matching gitleaks, and a failure in CI, where a skip would mean a week with no analysis and a green
# run saying otherwise.
function Invoke-CodeQL {
  $cli = if ($env:CODEQL_CLI) { $env:CODEQL_CLI } else { (Get-Command codeql -ErrorAction SilentlyContinue)?.Source }
  if (-not $cli) {
    if ($env:GITHUB_ACTIONS -eq 'true') {
      Invoke-Step 'CodeQL CLI present' { throw 'No CodeQL CLI: CODEQL_CLI is unset and codeql is not on PATH.' }
    }
    else {
      Write-Host ''
      Write-Host 'The CodeQL CLI is not installed: the analysis did NOT run locally. The weekly Monitoring run still runs it.' -ForegroundColor Yellow
      Add-Note 'CodeQL (C#, JavaScript/TypeScript)' 'SKIPPED - CLI not installed'
    }
    return
  }

  # Databases are large and rebuilt every run, so they live outside the checkout and go when the run does.
  $databases = Join-Path ([System.IO.Path]::GetTempPath()) "synapticlens-codeql-$([guid]::NewGuid())"
  $null = New-Item -ItemType Directory -Path $databases
  # A report left by an earlier run must not stand in for one this run failed to write.
  Remove-Item (Join-Path $repo 'codeql-*.sarif') -Force -ErrorAction Ignore
  try {
    # **C# is extracted by tracing a real compile, and a compile that does not happen extracts nothing.** So the
    # build is non-incremental — an up-to-date project is skipped and silently missing from the database — and
    # runs with no shared compiler server and no reused MSBuild nodes, either of which compiles in a process
    # started outside the tracer. The node pool is emptied first for the same reason the backend group empties it.
    # The OpenAPI document is not generated: that step runs the built API in a child shell, compiles nothing the
    # analysis needs, and would rewrite a tracked file.
    Invoke-Step 'build-server shutdown (CodeQL)' { dotnet build-server shutdown }
    $built = @{}
    Invoke-Step 'CodeQL database (C#, traced Release build)' {
      & $cli database create (Join-Path $databases 'csharp') --language=csharp --source-root=. --overwrite `
        --command='dotnet build SynapticLens.slnx -c Release --no-incremental -nodeReuse:false -p:UseSharedCompilation=false -p:OpenApiGenerateDocumentsOnBuild=false'
    } -OnFailure {
      # The macOS bundle's C# extractor is an x86-64 binary. On Apple Silicon without Rosetta the tracer sees
      # every compile, cannot start the extractor for any of them, and CodeQL reports only that it saw C# it
      # could not process — which names neither the architecture nor the remedy.
      if ($IsMacOS -and [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64' -and
        -not (Test-Path '/Library/Apple/usr/share/rosetta/rosetta')) {
        "The CodeQL bundle's C# extractor is x86-64 and this Apple Silicon Mac has no Rosetta 2, so no compile"
        'could be extracted. Install Rosetta (softwareupdate --install-rosetta) or rely on the weekly Monitoring run.'
      }
    }
    $built['csharp'] = $script:Results[-1].Status -eq 'pass'
    # JavaScript and TypeScript need no build. The config scopes extraction to tracked source, so a local run
    # reads what CI reads and not build output, coverage reports or another worktree's tree.
    Invoke-Step 'CodeQL database (JavaScript/TypeScript)' {
      & $cli database create (Join-Path $databases 'javascript') --language=javascript --source-root=. --overwrite `
        --build-mode=none --codescanning-config=.github/codeql/codeql-config.yml
    }
    $built['javascript'] = $script:Results[-1].Status -eq 'pass'

    foreach ($language in 'csharp', 'javascript') {
      # A failed create leaves a partial database behind, so the step's own verdict decides, not the directory.
      if (-not $built[$language]) {
        Add-Note "CodeQL analysis ($language)" 'SKIPPED - its database was not created'
        continue
      }
      $database = Join-Path $databases $language
      $sarif = Join-Path $repo "codeql-$language.sarif"
      # The default code-scanning suite: the high-precision queries, path injection among them, which is what
      # GitHub runs when nobody chooses. A suite with more noise is a choice to make with the first results in.
      # **C# adds this repository's own sources and sinks, without which it can report nothing**: the network
      # bytes are not sources to CodeQL's models, and every file write goes through System.IO.Abstractions, which
      # the standard path-injection query has no sink for. `.github/codeql/csharp-models` and `csharp-queries`
      # say how; `design.md`'s CodeQL row says why.
      $extra = if ($language -eq 'csharp') {
        '.github/codeql/csharp-queries', '--additional-packs=.github/codeql', '--model-packs=synapticlens/csharp-models'
      }
      else { @() }
      Invoke-Step "CodeQL analysis ($language)" {
        & $cli database analyze $database "codeql/$language-queries:codeql-suites/$language-code-scanning.qls" @extra `
          --format=sarif-latest --output=$sarif --sarif-category="/language:$language" --threads=0
        if ($LASTEXITCODE -eq 0) {
          $results = @((Get-Content $sarif -Raw | ConvertFrom-Json).runs | ForEach-Object { $_.results })
          Write-Host "$($results.Count) result(s) in $sarif"
          $results | Group-Object ruleId | Sort-Object Count -Descending |
            ForEach-Object { Write-Host ("  {0,4}  {1}" -f $_.Count, $_.Name) }
        }
      }
    }
  }
  finally { Remove-Item $databases -Recurse -Force -ErrorAction SilentlyContinue }
}

function Get-MutationReport {
  # The newest report Stryker wrote. One place, because two callers reading it their own way is how they come to
  # disagree about which run they are describing.
  [string]$outputRoot = Join-Path $repo 'tests/SynapticLens.Hl7.Core.Tests/StrykerOutput'
  $report = Get-ChildItem -Path $outputRoot -Filter 'mutation-report.json' -Recurse -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1

  if (-not $report) {
    throw "Stryker exited 0 but wrote no mutation-report.json under $outputRoot, so what it ran cannot be established."
  }
  return (Get-Content -Raw -LiteralPath $report.FullName | ConvertFrom-Json)
}

function Show-SurvivingMutants {
  # **The survivors are the output worth reading; the score is not.** `--break-at 0` means the number gates
  # nothing, and the HTML report it is written to gets opened by nobody — so a diff run's real finding, "a test
  # would not have caught this change", has until now been invisible unless somebody went looking. Google's
  # published mutation-testing practice is built on exactly this inversion: surface individual survivors at
  # review time, and judge the tool by whether anyone acts on one.
  #
  # Diff runs only. The monthly whole-codebase run has hundreds of survivors, and a list that long is the noise
  # this exists to remove.
  #
  # Console *and* the run summary, following the findings block at the foot of this script — a report that
  # requires opening a log and scrolling is the shape of check nobody reads.
  param([Parameter(Mandatory)]$Report)

  $survivors = foreach ($file in $Report.files.PSObject.Properties) {
    foreach ($mutant in $file.Value.mutants) {
      if ($mutant.status -eq 'Survived') {
        [pscustomobject]@{
          File     = Split-Path -Leaf $file.Name
          Line     = $mutant.location.start.line
          Mutator  = $mutant.mutatorName
          Replaced = $mutant.replacement
        }
      }
    }
  }
  $survivors = @($survivors)
  if ($survivors.Count -eq 0) {
    Write-Host '    No surviving mutants in this diff.' -ForegroundColor Green
    return
  }

  # Grouped by file, worst first: 134 of 141 landing in one file is itself the finding on a change like that.
  $groups = $survivors | Group-Object File | Sort-Object Count -Descending
  # ASCII in console output on purpose, as the findings block below explains: this text lands in CI logs and
  # terminals with varying code pages.
  Write-Host ""
  Write-Host "==> $($survivors.Count) mutant(s) survived - a test would not have caught these" -ForegroundColor Yellow
  foreach ($group in $groups) {
    Write-Host "    $($group.Name) ($($group.Count))" -ForegroundColor Yellow
    foreach ($row in ($group.Group | Sort-Object Line | Select-Object -First 10)) {
      Write-Host "      :$($row.Line) $($row.Mutator) -> $($row.Replaced)" -ForegroundColor DarkYellow
    }
    if ($group.Count -gt 10) {
      Write-Host "      ...and $($group.Count - 10) more" -ForegroundColor DarkYellow
    }
  }

  if ($env:GITHUB_STEP_SUMMARY) {
    $md = @("### $($survivors.Count) mutant(s) survived this diff", '',
      'Each is a change Stryker made that the suite still passed. Where one would be a real defect, something',
      'wants a test; where it would not, the mutant is not worth killing.', '')
    foreach ($group in $groups) {
      $md += "**$($group.Name)** ($($group.Count))", ''
      foreach ($row in ($group.Group | Sort-Object Line | Select-Object -First 10)) {
        $md += "- ``:$($row.Line)`` $($row.Mutator) -> ``$($row.Replaced)``"
      }
      if ($group.Count -gt 10) {
        $md += "- ...and $($group.Count - 10) more"
      }
      $md += ''
    }
    $md -join "`n" | Add-Content -Path $env:GITHUB_STEP_SUMMARY -Encoding utf8
  }
}

function Get-ChangedLineRanges {
  # The lines each changed file gained or altered between -Since and HEAD, as 1-based inclusive [start, end]
  # pairs keyed by repository path — read from `git diff --unified=0` hunk headers, so no context lines are
  # counted as changed. A hunk adding nothing (a pure deletion) has no lines of its own and is left out: there is
  # no code of that change's left to mutate.
  param([Parameter(Mandatory)][string]$Since, [Parameter(Mandatory)][string]$Pathspec)

  $ranges = @{}
  $current = $null
  foreach ($line in (git -C $repo diff --unified=0 --no-color --no-ext-diff $Since HEAD -- $Pathspec)) {
    if ($line -match '^\+\+\+ b/(.+)$') {
      $current = $Matches[1]
      continue
    }
    if ($line -match '^\+\+\+ /dev/null') {
      $current = $null # a deleted file has nothing left to mutate
      continue
    }
    if ($current -and $line -match '^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@') {
      [int]$start = $Matches[1]
      [int]$count = if ($Matches.ContainsKey(2)) { $Matches[2] } else { 1 }
      if ($count -eq 0) { continue }
      if (-not $ranges.ContainsKey($current)) { $ranges[$current] = [System.Collections.Generic.List[int[]]]::new() }
      $ranges[$current].Add(@($start, ($start + $count - 1)))
    }
  }
  if ($LASTEXITCODE -ne 0) {
    throw "git diff against '$Since' failed, so the changed lines are unknown."
  }
  return $ranges
}

function ConvertTo-StrykerSpans {
  # **Stryker's `{a..b}` spans count characters, not lines** — a method's line numbers select none of its
  # mutants (design.md, "Mutation testing", has the measurement). So each changed line
  # range becomes the offsets of its first character and of the end of its last line, in the text Stryker will
  # read: the file on disk, BOM excluded, as .NET strings index it.
  param([Parameter(Mandatory)][string]$Text, [Parameter(Mandatory)]$LineRanges)

  $lineStarts = [System.Collections.Generic.List[int]]::new()
  $lineStarts.Add(0)
  for ($i = 0; $i -lt $Text.Length; $i++) {
    if ($Text[$i] -eq "`n") { $lineStarts.Add($i + 1) }
  }

  $spans = foreach ($range in $LineRanges) {
    [int]$first = [Math]::Min($range[0], $lineStarts.Count) - 1
    [int]$last = [Math]::Min($range[1], $lineStarts.Count)
    [int]$from = $lineStarts[$first]
    [int]$to = if ($last -lt $lineStarts.Count) { $lineStarts[$last] - 1 } else { $Text.Length }
    "{$from..$to}"
  }
  return ($spans -join '')
}

function Assert-DiffMutantsWereSelected {
  # **A diff-scoped run that selects nothing must fail, not pass.** Stryker exits 0 when every mutant is
  # filtered away, so "the tool ran" and "the tool checked something" are different facts and only the first is
  # in the exit code. That gap shipped once already: inside a git worktree `--since` discarded all 1,839 mutants
  # as "Removed by since filter", tested 0, printed "Stryker was unable to calculate a mutation score", and
  # exited 0 — a required check reporting green over zero verification, on every feature branch, since every
  # session works in a worktree.
  #
  # The selection mechanism is fixed below, but this guard is deliberately about the *symptom* rather than that
  # cause: any future regression in file selection returns to the same silent pass, and nothing else would
  # notice. Read from the report rather than from stdout, matching how every other verdict in this script is
  # established.
  #
  # `Ignored` and `CompileError` are the two statuses that mean "not selected"; everything else — including
  # `NoCoverage`, which is a real finding about a mutant nothing covers — means selection worked.
  #
  # **Selection is by changed line, so zero can be the right answer**: a change to comments, or to `const`
  # entries Stryker has no mutator for, leaves nothing to mutate. The line numbers in the report are what tell the
  # two apart, independently of the character spans that did the selecting: a mutant lying wholly on changed lines
  # that the mutate filter still removed means those spans were computed wrong, and that fails however many other
  # mutants were selected. Only mutants *wholly* inside a range count, because Stryker selects no mutant that
  # merely overlaps one — an expression spanning changed and unchanged lines is outside the diff by that rule.
  param([Parameter(Mandatory)]$Report, [Parameter(Mandatory)][hashtable]$ChangedLines)

  [int]$selected = 0
  $misfiltered = [System.Collections.Generic.List[string]]::new()
  $unreported = [System.Collections.Generic.HashSet[string]]::new([string[]]@($ChangedLines.Keys))
  foreach ($file in $Report.files.PSObject.Properties) {
    [string]$reportPath = $file.Name -replace '\\', '/'
    $ranges = foreach ($key in $ChangedLines.Keys) {
      if ($reportPath.EndsWith('/' + $key)) {
        [void]$unreported.Remove($key)
        $ChangedLines[$key]
      }
    }
    foreach ($mutant in $file.Value.mutants) {
      if ($mutant.status -ne 'Ignored' -and $mutant.status -ne 'CompileError') {
        $selected++
      }
      $inside = @($ranges | Where-Object {
          $_[0] -le $mutant.location.start.line -and $mutant.location.end.line -le $_[1]
        }).Count -gt 0
      if ($inside -and $mutant.status -eq 'Ignored' -and $mutant.statusReason -like '*mutate filter*') {
        $misfiltered.Add("$(Split-Path -Leaf $reportPath):$($mutant.location.start.line) $($mutant.mutatorName)")
      }
    }
  }

  # The silent pass this guard exists for, in its current shape: a changed file Stryker never looked at leaves no
  # mutant to be misfiltered, and would otherwise read as a change with nothing to mutate.
  if ($unreported.Count -gt 0) {
    throw "Stryker's report does not include changed file(s) $(@($unreported) -join ', '), so they were not considered at all."
  }

  if ($misfiltered.Count -gt 0) {
    throw @"
Stryker's mutate filter removed $($misfiltered.Count) mutant(s) lying wholly on changed lines, so the character spans
ConvertTo-StrykerSpans passed do not cover the lines git diff reported. First few: $(($misfiltered | Select-Object -First 5) -join '; ')
"@
  }

  if ($selected -eq 0) {
    Write-Host '    No mutable code on the changed lines: comments, constants or declarations only.' -ForegroundColor DarkGray
    return
  }

  Write-Host "    $selected mutant(s) selected." -ForegroundColor DarkGray
}

function Get-DirtyTrackedFiles {
  # **Tracked files only** (`--untracked-files=no`): Stryker writes StrykerOutput/ and build artifacts on every
  # run, and a guard that reported those would cry wolf until nobody read it. What matters is a file git is
  # already following changing while a mutant is switched on.
  [string[]]$lines = @(git -C $repo status --porcelain --untracked-files=no)
  if ($LASTEXITCODE -ne 0) {
    throw "git status failed, so what the mutation run touched cannot be established."
  }
  # Porcelain is `XY path`; the status letters differ between "dirty before" and "dirty after" for the same
  # file, so the path alone is what the two snapshots are compared on.
  #
  # **The comma is load-bearing**: PowerShell unrolls a returned empty array to *nothing*, so a clean tree
  # would hand the caller `$null` and the comparison would fail to bind — on the ordinary run, where the tree
  # is clean and the guard has least to say. Wrapping keeps an empty array an empty array.
  [string[]]$paths = @($lines | Where-Object { $_.Length -gt 3 } | ForEach-Object { $_.Substring(3).Trim('"') })
  return , $paths
}

function Assert-NoTrackedFileWasRewritten {
  # **A mutation run must leave the working tree as it found it.** The tests that keep a generated file current
  # rewrite it whenever their output differs, and under Stryker a mutant is exactly what makes it differ — so
  # `docs/reference/supported-standards.md` can come back with a mutant's empty cells and every step green.
  # CI is unaffected, its checkout being
  # thrown away; the local run is the only place it can reach `main` from, and a commit made afterwards ships it.
  #
  # **The lockout is the fix and this is the guard on it**: SYNAPTICLENS_GENERATED_DOCS_READONLY tells those
  # tests to report drift rather than rewrite it, and this says so when something rewrote a tracked file anyway.
  # A future test of the same shape that never heard of the variable is caught here rather than in a commit.
  #
  # **Reports, never restores.** A whole-codebase run takes over an hour, and reverting an edit somebody made
  # in that window would be a gate destroying work — so it names the files and the one-line remedy instead.
  param([Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Before, [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$After)

  [string[]]$rewritten = @($After | Where-Object { $_ -notin $Before })
  if ($rewritten.Count -eq 0) {
    return
  }

  throw ("The mutation run rewrote $($rewritten.Count) tracked file(s), so the working tree now holds a " +
    "mutant's output rather than the repository's: $($rewritten -join ', '). Discard them with " +
    "`git checkout -- $($rewritten -join ' ')` before committing, and find what wrote them: a test that " +
    "regenerates a tracked file must stand down while SYNAPTICLENS_GENERATED_DOCS_READONLY is set.")
}

function Assert-NoMethodLostItsMutants {
  # **A mutant that will not compile costs its whole method, and the score says nothing about it.** Stryker
  # cannot attribute a CS0165 to one mutant — the diagnostic lands at the *use* of a pattern variable, not
  # inside the mutated node — so it rolls back every mutant in the enclosing method and carries on. The run
  # stays green and the report's score is computed over what survived that cull, so a large method can be
  # graded by nothing at all (design.md, "Mutation testing").
  #
  # **A ceiling rather than zero, because not every one of these is ours to fix.** Roughly half arise where
  # Stryker mutates a construct no mutant of which can type-check — a target-typed conditional, a method group
  # in a LINQ call — and writing worse C# to please the tool is a bad trade. The ones that *are* ours share one
  # shape, stated in coding-guidelines.md: a pattern variable is tested alone and used inside that test's body.
  # So the number is pinned, and a rise above it is a method that has just gone dark.
  param([Parameter(Mandatory)]$Report, [Parameter(Mandatory)][int]$Ceiling)

  $byFile = @{}
  foreach ($file in $Report.files.PSObject.Properties) {
    [int]$count = @($file.Value.mutants | Where-Object { $_.status -eq 'CompileError' }).Count
    if ($count -gt 0) { $byFile[(Split-Path -Leaf $file.Name)] = $count }
  }

  [int]$total = 0
  foreach ($count in $byFile.Values) { $total += $count }
  if ($total -le $Ceiling) {
    return
  }

  [string]$worst = ($byFile.GetEnumerator() | Sort-Object Value -Descending |
      Select-Object -First 5 | ForEach-Object { "$($_.Key) ($($_.Value))" }) -join ', '
  throw ("$total mutant(s) failed to compile, above the ceiling of $Ceiling, so at least one method is now " +
    "graded by nothing: $worst. A pattern variable joined to its own use by '||', or read after a guard " +
    "clause a mutant can empty, is the shape that does this — test it alone and use it inside that test's " +
    "body (coding-guidelines.md). Raise the ceiling only with the reason written down.")
}

function Assert-MutantsWereTested {
  # **The probe's entire verdict, because Stryker exits 0 over a run that tested nothing.** A toolchain change is
  # proved by four things happening — the project builds, mutants are produced, the suites run against them, and
  # a parsable report comes out — and only the first of those is in the exit code.
  #
  # **Sibling of Assert-DiffMutantsWereSelected, and it stops one step later.** There a mutant nothing covers is
  # a real finding about the code, so selection is the bar; here `NoCoverage` across the board would mean the
  # suites never ran, which is half of what a probe exists to establish. Killed, Survived and Timeout are the
  # three statuses that mean a test actually executed against the mutant.
  param([Parameter(Mandatory)]$Report, [Parameter(Mandatory)][string]$File)

  $mutants = @(
    foreach ($reported in $Report.files.PSObject.Properties) {
      if (($reported.Name -replace '\\', '/').EndsWith('/' + $File)) { $reported.Value.mutants }
    }
  )

  if ($mutants.Count -eq 0) {
    throw "Stryker's report contains no mutants for $File, so this run proved nothing about the tool. Either the mutate filter no longer selects that file, or it was never analysed."
  }

  [int]$tested = @($mutants | Where-Object { $_.status -in @('Killed', 'Survived', 'Timeout') }).Count
  if ($tested -eq 0) {
    throw "Stryker produced $($mutants.Count) mutant(s) for $File and tested none of them, so the suites never ran against a mutant. The probe needs the whole pipeline, not just mutation."
  }

  Write-Host "    $tested of $($mutants.Count) mutant(s) in $File were tested." -ForegroundColor DarkGray
}

function Invoke-Mutation {
  # **`--project` is required**: Hl7.Core.Tests references both Core and Hl7.Core, so Stryker cannot infer
  # which to mutate and refuses to start ("Test project contains more than one project reference").
  #
  # **Three test projects, and it stops there on measured returns.** Conformance.Tests pins the sourced HL7 and
  # IHE values, the category of mutant Hl7.Core's own suite lets survive (design.md, "Mutation testing", has the
  # scores). Generator.Tests is third because `GeneratableTypesFor` lives in Hl7.Core while its tests do not.
  # Adding the remaining four behavioural suites roughly quadrupled the run for 1.3 points, with timeouts
  # rising 22 to 38; Architecture.Tests asserts on regions and doc layout, so it would cost runtime and kill
  # nothing.
  #
  # `$strykerArgs` rather than `$args`, which is a PowerShell automatic variable and would be silently wrong.
  [string[]]$strykerArgs = @(
    '--project', 'SynapticLens.Hl7.Core.csproj',
    '--test-project', './SynapticLens.Hl7.Core.Tests.csproj',
    '--test-project', '../SynapticLens.Conformance.Tests/SynapticLens.Conformance.Tests.csproj',
    '--test-project', '../SynapticLens.Hl7.Generator.Tests/SynapticLens.Hl7.Generator.Tests.csproj'
  )
  [string]$label = 'mutation (Stryker, Hl7.Core)'

  # Stated once: `--project` above and the `-Since` diff filter below must name the same project, and two
  # places holding one path is how they drift.
  [string]$sourceProjectDir = 'src/SynapticLens.Hl7.Core'

  # **The probe's subject, designated rather than discovered.** A file picked at run time — the smallest, the
  # first — makes the probe's cost and its verdict move on their own, and a run whose scope nobody can predict
  # is one nobody reads. `Hl7Encoder.cs` is small, has no dependencies of its own, and is covered by both
  # EncoderTests and the parsing conformance suite: covered is the property that matters, because an uncovered
  # file would prove Stryker mutates without proving anything runs.
  [string]$probeFile = 'Hl7Encoder.cs'

  # Stryker defaults to half the cores. Computed rather than constant, because a value sized for the runner
  # would halve a workstation and one sized for a workstation would oversubscribe the runner. Capped at 12,
  # which is as far as this has been measured.
  [int]$concurrency = [Math]::Min([Environment]::ProcessorCount, 12)
  $strykerArgs += @('--concurrency', $concurrency)

  # The floor lives in stryker-config.json, because Stryker requires `break <= low` and supplying one here
  # means restating both.

  # `-Since` asks a **different question, not a cheaper one**: whether a test would have caught you breaking
  # what you just wrote, where the full run asks how well the library is tested.
  #
  # **The changed files come from the git CLI; Stryker's own `--since` is worktree-blind and must not be used.**
  # It embeds LibGit2Sharp, and a worktree's `.git` is a file pointing elsewhere — inside one it discards every
  # mutant and still exits 0. `--mutate` globs from `git diff` select the same set and involve no embedded git.
  if ($Since) {
    [string[]]$changedSources = @(
      git -C $repo diff --name-only $Since HEAD -- "$sourceProjectDir/*.cs" |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
    )
    if ($LASTEXITCODE -ne 0) {
      Invoke-Step "mutation (Stryker, changed since $Since)" {
        throw "git diff against '$Since' failed, so the changed-file set is unknown. A shallow clone has no base commit; CI passes fetch-depth: 0 for this reason."
      }
      return
    }

    # **Skipped explicitly, never a zero-mutant run.** Reporting "0 mutants tested" is the exact shape of the
    # failure this whole path exists to remove — indistinguishable from a broken selection. A change touching
    # only test files lands here, which is a real narrowing against Stryker's `--since` (it re-tests mutants
    # covered by a changed test): the alternative is mutating the whole library whenever a test moves, which
    # costs more than the diff run was ever worth. The counts and the date they were taken are in
    # docs/reference/design.md, which is their one home — a figure repeated into a comment is one nothing
    # re-measures.
    #
    # **The note says *committed*, because that is what was read.** The diff is against `HEAD`, so a file edited
    # only in the working tree is invisible here and the group skips — and run the gate before committing and an
    # unqualified "no source changed" reports success having seen nothing, which is the trap
    # docs/guidelines/code-review.md states in general. Selecting from the working tree instead is the rejected
    # alternative: it would make a run unreproducible, and line selection already refuses the overlapping case, where a
    # file changed in the committed diff *and* edited since lands its character spans in the wrong place.
    if ($changedSources.Count -eq 0) {
      Add-Note "mutation (Stryker, changed since $Since)" "skipped (no committed $sourceProjectDir change since $Since)"
      return
    }

    # **By changed line, not by changed file.** Selecting whole files prices a change by the size of what it
    # touches rather than by the change, which can exceed any runner guard (design.md, "Mutation testing", has
    # the run that did). Line spans are also the question this run asks — whether a test would catch you
    # breaking *what you wrote* — where mutants on untouched lines answered a different one.
    #
    # Spans come from the committed diff and are placed in the file Stryker reads from disk, so the two must be
    # the same text. A changed file with uncommitted edits is refused rather than mutated at the wrong offsets.
    $changedLines = Get-ChangedLineRanges -Since $Since -Pathspec "$sourceProjectDir/*.cs"
    foreach ($path in $changedSources) {
      if (-not $changedLines.ContainsKey($path)) { continue } # deletions only: nothing of the change to mutate
      git -C $repo diff --quiet HEAD -- $path
      if ($LASTEXITCODE -ne 0) {
        Invoke-Step "mutation (Stryker, changed since $Since)" {
          throw "$path has uncommitted changes, and -Since selects committed lines. Commit, then run again."
        }
        return
      }
      [string]$text = [System.IO.File]::ReadAllText((Join-Path $repo $path))
      # Relative to the mutated project rather than a bare file name, so two files sharing a name in different
      # folders cannot select each other.
      $strykerArgs += @('--mutate', ('**/' + $path.Substring($sourceProjectDir.Length + 1) +
          (ConvertTo-StrykerSpans -Text $text -LineRanges $changedLines[$path])))
    }
    if ($changedLines.Count -eq 0) {
      Add-Note "mutation (Stryker, changed since $Since)" "skipped (no committed $sourceProjectDir source line added or changed since $Since)"
      return
    }
    $label = "mutation (Stryker, changed lines in $($changedLines.Count) file(s) since $Since)"
  }
  elseif ($ToolProbe) {
    # **Asks whether the tool still works, which no other run asks.** The mutation job is gated on the diff
    # holding C#, so a change to Stryker's own version, its config, or this script skipped it entirely: 4.16.0
    # went to 5.0.0 with nothing exercising the new major until a feature branch found out. Mutating one covered
    # file proves the whole pipeline — restore, build, analyse, mutate, run the suites, write a report — at a
    # cost the diff run's question could never justify paying on a change with no C# in it.
    #
    # **The subject is guarded rather than assumed.** A designated path that quietly stops matching leaves
    # Stryker mutating the whole project or nothing at all, and both read as a pass.
    if (-not (Test-Path (Join-Path $repo "$sourceProjectDir/$probeFile"))) {
      Invoke-Step "mutation (Stryker, toolchain probe on $probeFile)" {
        throw "$sourceProjectDir/$probeFile no longer exists, so the probe has no subject. Point `$probeFile at another small, covered file in that project."
      }
      return
    }

    # Relative to the mutated project, matching the diff branch above: two files sharing a name in different
    # folders cannot select each other.
    $strykerArgs += @('--mutate', "**/$probeFile")
    $label = "mutation (Stryker, toolchain probe on $probeFile)"
  }

  # **The floor does not apply to either scoped run**, and overriding it back to 0 is deliberate rather than an
  # oversight. A codebase floor is a statement about every mutant in the library; a diff can hold five, and five
  # mutants scoring 60% says nothing a reasonable person would gate a merge on — while the probe's subject is a
  # file nobody changed, whose score is a fact about the suite rather than about the change. What both gate on
  # is that Stryker ran and tested something, with the score there to be read.
  #
  # One literal, deliberately: app/scripts/lib/mutation-floor.mjs pins design.md against the *first*
  # `'--break-at', '<n>'` pair in this file, so a second copy is exactly the drift that gate exists to catch.
  if ($Since -or $ToolProbe) {
    $strykerArgs += @('--break-at', '0')
  }

  # **No longer -Advisory, and breakage gates whatever the score does.** The floor lives in stryker-config.json
  # and is deliberately not restated here; it applies to the whole-codebase run, while a diff run overrides it
  # with the `--break-at 0` above, so *there* Stryker exits non-zero only when it fails to *run*.
  #
  # That last case is precisely the failure that hid for over a month: Stryker refused to start for want of
  # --project, the advisory wrapper reported the refusal as a finding, and the job went green while nothing was
  # mutated. Gating on breakage costs nothing when the tool works and makes that state impossible to miss.
  # **What the tree looked like before a mutant existed.** Compared after the run by
  # Assert-NoTrackedFileWasRewritten, whose comment says why this is worth a snapshot.
  [string[]]$trackedBefore = Get-DirtyTrackedFiles

  # **The number of mutants Stryker may fail to compile before a method has gone dark**, read by
  # Assert-NoMethodLostItsMutants on the whole-codebase run — and therefore measured on *that* run, which
  # design.md, "Mutation testing", records. **A scoped run reports fewer**, because a mutant in a file the
  # `--mutate` filter excludes is dropped before it is ever compiled, so a scoped count is not this number. Set
  # at the measured figure, not above it: headroom here is a method going dark with nothing saying so, which
  # is the whole failure this exists to catch. The rest are constructs no mutant of which can type-check.
  [int]$compileErrorCeiling = 226

  $env:SYNAPTICLENS_GENERATED_DOCS_READONLY = '1'
  try {
    Invoke-Step $label {
      dotnet tool restore | Out-Null
      dotnet stryker @strykerArgs
      # Only when Stryker itself succeeded: a non-zero exit is already the failure, and asserting on the report of
      # a run that broke would replace a real message with a confusing one.
      if ($LASTEXITCODE -eq 0 -and $Since) {
        $report = Get-MutationReport
        Assert-DiffMutantsWereSelected -Report $report -ChangedLines $changedLines
        Show-SurvivingMutants -Report $report
      }
      # No survivors reported for a probe: they belong to a file nobody changed, so the list is noise rather than
      # a finding, and the score it would invite reading gates nothing.
      elseif ($LASTEXITCODE -eq 0 -and $ToolProbe) {
        Assert-MutantsWereTested -Report (Get-MutationReport) -File $probeFile
      }
      # **The whole-codebase run is the one that claims to describe the library**, so it is the one where a
      # method quietly dropping out of the score is a failure rather than a note. A diff run gets the count
      # below instead: a branch touching an awkward method is not a defect in that branch.
      elseif ($LASTEXITCODE -eq 0) {
        Assert-NoMethodLostItsMutants -Report (Get-MutationReport) -Ceiling $compileErrorCeiling
      }
    } -WorkingDirectory (Join-Path $repo 'tests/SynapticLens.Hl7.Core.Tests')
  }
  finally {
    # Scoped to the run rather than left set: everything after this in the same session is an ordinary local
    # run, where regenerating a drifted file is the behaviour people rely on.
    Remove-Item Env:SYNAPTICLENS_GENERATED_DOCS_READONLY -ErrorAction SilentlyContinue
  }

  if ($Since) {
    # Read rather than gated, per the branch above. A missing report means Stryker did not get that far, and
    # its own failure is already the row worth reading.
    try {
      [int]$uncompilable = @(
        foreach ($file in (Get-MutationReport).files.PSObject.Properties) {
          $file.Value.mutants | Where-Object { $_.status -eq 'CompileError' }
        }
      ).Count
      if ($uncompilable -gt 0) {
        Add-Note $label "$uncompilable mutant(s) did not compile, so their methods are ungraded"
      }
    }
    catch { }
  }

  Invoke-Step 'mutation left the working tree alone' {
    Assert-NoTrackedFileWasRewritten -Before $trackedBefore -After (Get-DirtyTrackedFiles)
  }
}

function Invoke-Duplication {
  $app = Join-Path $repo 'app'
  # Gated at zero on the **clone count read from the report**, not jscpd's own threshold: a percentage silently
  # grows headroom as the codebase does, so enough un-duplicated code lets new copy-paste fit the same ratio.
  #
  # Every allowed pair is interface-conformance *shape* rather than duplicated logic — what two implementations
  # of one contract unavoidably look like once the extractable part is extracted. Adding an entry should be
  # rare and argued; the reason sits on the entry, which is what keeps the two from drifting apart.
  $allowed = @(
    # IHl7Codec's shape: <inheritdoc/>, two signatures, two delegations. The algorithm is in UnframedExchange.
    @('DatagramCodec.cs', 'RawCodec.cs'),
    # ITransportEndpoint's shape: ListeningPort and OpenAsync around one TaskCompletionSource.
    @('HttpTransport.cs', 'UdpTransport.cs'),
    # Route registration against itself. A helper hiding the route shape would be harder to scan.
    @('ApiEndpoints.cs', 'ApiEndpoints.cs')
  )

  # Conditional for the same reason as the docs and dead-code groups': neither exists to verify a clean install,
  # and wiping a working tree's node_modules on every local run is the cost that stops people running the gate.
  if (-not (Test-Path (Join-Path $app 'node_modules'))) {
    Invoke-Step 'npm ci' { npm ci } -WorkingDirectory $app
  }

  # **jscpd skips a file over its size limits without saying so**, and counts it as neither clean nor duplicated,
  # so this step is what makes a clean scan mean every file was read. It runs first and on its own, rather than
  # chained inside `npm run duplication`: that output is discarded below, and a chained failure would leave the
  # scan to read the previous run's report.
  Invoke-Step 'duplication: every file within jscpd limits' {
    node scripts/check-jscpd-limits.mjs
  } -WorkingDirectory $app

  # jscpd is a pinned devDependency reached through `npm run duplication`, never a registry fetch. A fetch prices
  # this step by conditions outside the repository — one unchanged commit can take seconds or minutes
  # (docs/guidelines/code-review.md) — and is the one install here that `actions/setup-node`'s npm cache
  # cannot serve. Going through an npm script rather than the binary is what lets knip see the dependency is
  # used; the script `cd`s to the repo root, where `.jscpd.json` and the report path both already are, so what
  # jscpd is handed is unchanged.
  Invoke-Step 'duplication (jscpd)' {
    # **The previous run's report is deleted first**, so that a scan which writes nothing fails below rather than
    # being judged on the last report left on disk — which reads as a real verdict, and outlives any change to
    # what jscpd is pointed at.
    $reportPath = Join-Path $repo 'jscpd-report/jscpd-report.json'
    Remove-Item $reportPath -ErrorAction SilentlyContinue
    npm run duplication | Out-Null
    if (-not (Test-Path $reportPath)) {
      Write-Host 'jscpd produced no report.' -ForegroundColor Red
      $global:LASTEXITCODE = 1
      return
    }

    # A report with no duplicates list is a report whose shape changed, not one that found nothing. Read as zero
    # clones, a renamed key would pass this gate on every run while it checked nothing — the way a jscpd bump
    # breaks it silently. An empty list is still a clean result.
    $report = Get-Content $reportPath -Raw | ConvertFrom-Json
    if ($null -eq $report.PSObject.Properties['duplicates']) {
      Write-Host 'jscpd-report.json has no duplicates list, so it is not the report shape this step reads.' -ForegroundColor Red
      $global:LASTEXITCODE = 1
      return
    }

    # Zero sources is a scan that read nothing, and it reports zero clones. A root glob that matches no file —
    # which an absolute Windows path in `.jscpd.json`'s `path` does — lands exactly here, and would pass.
    if (-not ($report.statistics.total.sources -gt 0)) {
      Write-Host 'jscpd read no source files, so its clean result checked nothing.' -ForegroundColor Red
      $global:LASTEXITCODE = 1
      return
    }

    # @($null).Count is 1, so an empty result set must be tested explicitly rather than counted.
    $duplicates = $report.duplicates
    $found = if ($null -eq $duplicates) { @() } else { @($duplicates) }

    $unexpected = @($found | Where-Object {
        $pair = @([IO.Path]::GetFileName($_.firstFile.name), [IO.Path]::GetFileName($_.secondFile.name)) | Sort-Object
        -not ($allowed | Where-Object { ((@($_) | Sort-Object) -join '|') -eq ($pair -join '|') })
      })

    if ($unexpected.Count -gt 0) {
      Write-Host "$($unexpected.Count) unexpected duplicate(s):" -ForegroundColor Red
      $unexpected | ForEach-Object {
        Write-Host "  $($_.lines) lines: $([IO.Path]::GetFileName($_.firstFile.name)) <-> $([IO.Path]::GetFileName($_.secondFile.name))" -ForegroundColor Red
      }
      Write-Host 'Extract the shared code, or add the pair to $allowed in check.ps1 with its reason.' -ForegroundColor Red
      $global:LASTEXITCODE = 1
    }
  } -WorkingDirectory $app
}

function Invoke-Smoke {
  $app = Join-Path $repo 'app'

  # Packaged unconditionally. Packaging is cheap (design.md, "Functional smoke suite"), cheap enough that a
  # staleness check would buy nothing and could be *wrong* — and a smoke run against a stale build is a
  # correctness failure wearing a passing badge, not a slow one. Determinism over speed picks the unconditional package.
  # No -Runtime: package.ps1 defaults to the host, which is the only value that can work, since electron-builder
  # reads the host to choose its target.
  Invoke-Step 'package (host target)' { pwsh -NoProfile -File (Join-Path $repo 'scripts/package.ps1') }

  # **Stop here if packaging failed, rather than driving an app that is not there.** A failed package produced
  # sixteen red flows whose only cause was a missing executable — one real finding wearing seventeen hats, and
  # the sixteen are the loud ones. Skipped rather than passed, so the summary says what happened; the packaging
  # step is gating, so the run still fails.
  if ($script:Results[-1].Status -eq 'FAIL') {
    Add-Note 'smoke (packaged app, Playwright)' 'SKIPPED - packaging failed, so there is no app to drive'
    return
  }

  # Gating within the group, deliberately: unlike the advisory checks, a failure here means the built product does
  # not work. The group is simply not part of the default set, so it never slows a routine pre-commit run.
  Invoke-Step 'smoke (packaged app, Playwright)' {
    npm run smoke
  } -WorkingDirectory $app
}

# --- Selection ------------------------------------------------------------------------------------------------
# ($groups is resolved at the top of the script, because the lock decision depends on it.)

Write-Host "Running: $($groups -join ', ')" -ForegroundColor Yellow

foreach ($g in $groups) {
  switch ($g) {
    'backend' { Invoke-Backend }
    'frontend' { Invoke-Frontend }
    'docs' { Invoke-Docs }
    'parity' { Invoke-Parity }
    'duplication' { Invoke-Duplication }
    'deadcode' { Invoke-DeadCode }
    'security' { Invoke-Security }
    'secrets' { Invoke-Secrets }
    'codeql' { Invoke-CodeQL }
    'mutation' { Invoke-Mutation }
    'smoke' { Invoke-Smoke }
  }
}

Write-Host ""
Write-Host "==> Summary" -ForegroundColor Cyan
$script:Results | Format-Table -AutoSize Step, Status

# Advisory results are the whole point of the security and quality groups, so they get their own heading rather
# than a row in a table someone skims. Report-only is only honest if the report is actually read.
$findings = @($script:Results | Where-Object { $_.Status -eq 'findings' })
if ($findings.Count -gt 0) {
  Write-Host ""
  # ASCII in console output on purpose: this text lands in CI logs and terminals with varying code pages, and a
  # mangled dash in the one heading that asks for action is a bad look. Prose elsewhere keeps its em dashes.
  Write-Host "==> Findings - not blocking, but triage them" -ForegroundColor Yellow
  foreach ($f in $findings) {
    Write-Host "    $($f.Step)" -ForegroundColor Yellow
    Write-Host "      cannot fail because: $($f.Reason)" -ForegroundColor DarkYellow
  }

  # Also to the run summary, which is the page a reader actually lands on. These findings went unread precisely
  # because seeing them meant opening a log and scrolling — and a check nobody reads is the thing the analyzer
  # policy in coding-guidelines.md says devalues the checks that do matter.
  if ($env:GITHUB_STEP_SUMMARY) {
    $md = @('### Findings - not blocking, but triage them', '')
    foreach ($f in $findings) {
      $md += "- **$($f.Step)** - cannot fail because: $($f.Reason)"
    }
    $md += ''
    $md -join "`n" | Add-Content -Path $env:GITHUB_STEP_SUMMARY -Encoding utf8
  }
}

$failed = @($script:Results | Where-Object { $_.Status -eq 'FAIL' })
if ($failed.Count -gt 0) {
  Write-Host "$($failed.Count) gating check(s) failed: $($failed.Step -join ', ')" -ForegroundColor Red
  # Named once, at the end, where a reader who scrolled past the per-step line still meets it. CI uploads this
  # directory, so the same evidence survives a runner that is gone by the time anyone reads the run.
  Write-Host "Each failure's output is kept under $script:LogDir." -ForegroundColor Yellow
  exit 1
}
# Nothing failed, so nothing was kept; the directory only exists if this run created it.
Remove-Item $script:LogDir -Recurse -Force -ErrorAction Ignore
Write-Host 'All gating checks passed.' -ForegroundColor Green
exit 0
