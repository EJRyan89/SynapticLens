#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Produce a packaged SynapticLens app for the host platform.
.DESCRIPTION
  Publishes the API and Worker as self-contained executables into publish/api, then runs the
  renderer build + electron-builder to produce the platform's artefact under app/release: an NSIS
  installer on Windows, an unpacked directory on Linux, an ad-hoc-signed SynapticLens.app on macOS.
  This is the source of truth for packaging — runnable by humans and CI without an agent runtime.

  electron-builder is not told which platform to build; it reads the host and the matching `build.<os>`
  block in app/package.json. So the Runtime parameter and the host must agree, which is why the default
  is read from the host and no caller overrides it.
.PARAMETER Runtime
  .NET runtime identifier. Defaults to the host's, because electron-builder builds for the host and the two
  must agree. Decides which self-contained publish is bundled, and therefore which artefact and apphost
  names are verified at the end.
.PARAMETER Configuration
  Build configuration (default Release).
#>
[CmdletBinding()]
param(
  [string]$Runtime = '',
  [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

# **`$ErrorActionPreference` does not cover native commands, and this script is nothing but native commands.**
# `dotnet` and `npm` never throw; they only set `$LASTEXITCODE`. Without the preference below, every failure is
# ignored and the script runs on into steps that cannot work, reporting the wrong thing four steps later —
# `npm ci` refused (a dev server holding a native .node) surfaces as `'vite' is not recognized`, and a publish
# that produced nothing surfaces as a *successfully built installer with no backend inside*, because
# electron-builder treats a missing extraResources source as a warning. Neither message names the cause.
#
# The language feature rather than a hand-rolled Invoke-Native wrapper: it covers all four calls below and every
# future one, where a wrapper covers only the calls someone remembered to wrap.
#
# **The null check is the load-bearing half.** On a pwsh without this preference the assignment would quietly
# create an ordinary variable and do nothing — the guard would be silently absent, which is the same shape as
# the bug it fixes. So refuse to start instead.
#
# `check.ps1` deliberately does the opposite and keeps its by-hand `$LASTEXITCODE` checks: it *must* continue
# past a failure to run the remaining steps and report them all. Linear pipeline versus result table — same
# hazard, opposite requirement.
if ($null -eq $PSNativeCommandUseErrorActionPreference) {
  throw 'This pwsh does not support $PSNativeCommandUseErrorActionPreference, so a failed publish or install would be ignored and packaging would produce a broken artefact. PowerShell 7.4+ (or 7.3 with that experimental feature enabled) is required.'
}
$PSNativeCommandUseErrorActionPreference = $true

# **Defaults to the host, because electron-builder has no choice about it.** It reads the host to pick its
# `build.<os>` block, so a Runtime naming another platform cannot produce a coherent package — it publishes one
# platform's binaries into another's shell. This defaulted to win-x64 regardless of host, which made
# `check.ps1 -Group smoke` unrunnable on Linux: the win-x64 publish failed while *generating openapi.json*,
# because that step runs the built assembly and there is no libhostpolicy.so for win-x64 on Linux.
#
# macOS is Apple Silicon only, and an Intel Mac is refused here rather than guessed at: osx-x64 is not in the
# projects' RuntimeIdentifiers, so emitting it would fail later in a locked restore, further from the cause — and
# publishing osx-arm64 on an Intel host would fail the same way the win-x64-on-Linux case above did, because
# generating openapi.json runs the built assembly.
if (-not $Runtime) {
  $arch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
  $Runtime = if ($IsWindows) { 'win-x64' } elseif ($IsLinux) { 'linux-x64' }
  elseif ($IsMacOS -and $arch -eq [System.Runtime.InteropServices.Architecture]::Arm64) { 'osx-arm64' }
  else {
    throw "No default runtime for this host ($arch). The declared RuntimeIdentifiers are win-x64, linux-x64 and osx-arm64."
  }
}
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$pub = Join-Path $repo 'publish/api'

Write-Host "==> Publishing API + Worker (self-contained, $Runtime)" -ForegroundColor Cyan
if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }
# Both publish into the same folder so the Worker exe sits next to the API for in-package worker launch.
dotnet publish (Join-Path $repo 'src/SynapticLens.Api/SynapticLens.Api.csproj') `
  -c $Configuration -r $Runtime --self-contained -o $pub --nologo
dotnet publish (Join-Path $repo 'src/SynapticLens.Hl7.Worker/SynapticLens.Hl7.Worker.csproj') `
  -c $Configuration -r $Runtime --self-contained -o $pub --nologo

Write-Host "==> Building renderer + installer (electron-builder)" -ForegroundColor Cyan
Push-Location (Join-Path $repo 'app')
try {
  # Diagnosed here, at the failure, rather than left to surface as the next step's confusing message. `npm ci`
  # removes node_modules *before* it repopulates, so a refusal part-way leaves the tree half-removed and every
  # later command fails on a missing binary instead of on the cause.
  #
  # The advice is printed unconditionally and worded conditionally, so nothing parses npm's stderr: capturing it
  # to pattern-match would mean a `2>&1 |` whose ErrorRecord behaviour under `Stop` is exactly the subtlety this
  # change exists to remove, and the match would drift with npm's wording. npm's own error is on screen directly
  # above this.
  try {
    if (Test-Path 'package-lock.json') { npm ci } else { npm install }
  }
  catch {
    Write-Host ''
    Write-Host 'The install above failed, so packaging stops here rather than running on into steps that' -ForegroundColor Red
    Write-Host 'cannot work. `npm ci` removes node_modules before it repopulates, so the tree may now be' -ForegroundColor Red
    Write-Host 'half-removed; check it before trusting anything under app/.' -ForegroundColor Red
    Write-Host 'If that error was EPERM or EBUSY on a file under node_modules, a process is holding it - most' -ForegroundColor Red
    Write-Host 'often a dev server still loading a native .node (lightningcss, via @tailwindcss/vite).' -ForegroundColor Red
    Write-Host 'Stopping a background task kills the wrapper, not always the child, so "I stopped Vite" and' -ForegroundColor Red
    Write-Host '"Vite is gone" are different facts. Check by command line rather than by having issued a stop:' -ForegroundColor Red
    Write-Host '  Get-CimInstance Win32_Process -Filter "Name=''node.exe''" | Select ProcessId,CommandLine' -ForegroundColor Yellow
    Write-Host 'Then re-run. Do not simply retry: a retry deletes the tree again and fails the same way.' -ForegroundColor Red
    throw
  }
  npm run dist
}
finally { Pop-Location }

# What counts as a successful package differs by target, so the check does too. Windows produces an NSIS
# installer; Linux and macOS use the `dir` target, which produces an unpacked app and no installer at all. Where
# electron-builder puts `extraResources` differs as well: `resources/` beside the executable on Windows and
# Linux, `Contents/Resources/` inside the bundle on macOS — which is the directory `process.resourcesPath`
# names at runtime, so it is the one apiLauncher.cjs resolves the API under.
$release = Join-Path $repo 'app/release'
$appHostName = 'SynapticLens.Api'
$workerHostName = 'SynapticLens.Hl7.Worker'
# Set by the targets with a single executable to assert; Windows asserts its installer instead.
$exe = $null

switch -Wildcard ($Runtime) {
  'win-*' {
    $installer = Get-ChildItem $release -Filter '*Setup*.exe' -ErrorAction SilentlyContinue |
      Select-Object -First 1
    if (-not $installer) {
      Write-Error 'No installer (*Setup*.exe) found in app/release.'
      exit 1
    }
    Write-Host "==> Installer: $($installer.FullName)" -ForegroundColor Green
    $resources = Join-Path $release 'win-unpacked/resources'
    # The installer is a compressed archive; the unpacked executable it was built from carries the same fuses.
    $fused = Join-Path $release 'win-unpacked/SynapticLens.exe'
    $appHostName += '.exe'
    $workerHostName += '.exe'
  }
  'linux-*' {
    $unpacked = Join-Path $release 'linux-unpacked'
    # `executableName` in package.json pins this, so it is asserted rather than discovered.
    $exe = Join-Path $unpacked 'synapticlens'
    $resources = Join-Path $unpacked 'resources'
    $fused = $exe
  }
  'osx-arm64' {
    # The bundle and its executable are named after `productName`, and the directory after the arch that
    # `build.mac` pins — `mac-arm64`, where an x64 build would write plain `mac`.
    $bundle = Join-Path $release 'mac-arm64/SynapticLens.app'
    $exe = Join-Path $bundle 'Contents/MacOS/SynapticLens'
    $resources = Join-Path $bundle 'Contents/Resources'
    # @electron/fuses takes the bundle and finds the framework binary inside it.
    $fused = $bundle
  }
  default {
    Write-Error "No artefact layout is known for runtime $Runtime."
    exit 1
  }
}

if ($exe) {
  if (-not (Test-Path $exe)) {
    Write-Error "No packaged executable at $exe."
    exit 1
  }
  Write-Host "==> Unpacked app: $exe" -ForegroundColor Green
}

# The bundled apphosts, and this is the assertion worth having rather than a bare exit code. Both the Electron
# main process (apiLauncher.cjs) and the Api's own worker dispatch (WorkerLauncherResolver) resolve these by
# name, per platform — and a resolver that misses one does not fail loudly, it falls back to a `dotnet` launcher
# needing a runtime a self-contained deployment does not ship, or to running in-process. So "the package built"
# and "the package contains what the launchers look for" are different facts, and only the second is useful.
foreach ($hostName in @($appHostName, $workerHostName)) {
  $bundled = Join-Path $resources "api/$hostName"
  if (-not (Test-Path $bundled)) {
    Write-Error "Packaged app is missing $hostName under $resources/api — the launchers resolve it by that exact name."
    exit 1
  }
}
Write-Host "==> Bundled apphosts verified: $appHostName, $workerHostName" -ForegroundColor Green

# The fuses, read back from the binary rather than trusted from package.json — the same distinction as the apphosts
# above. electron-builder flips them from `build.electronFuses`, and a key it ignores or an upgrade renames would
# ship every fuse at its permissive default while the config still read correctly. The policy the binary is held
# to lives in app/scripts/lib/fusePolicy.mjs, independently of that config.
node (Join-Path $repo 'app/scripts/verify-fuses.mjs') $fused
