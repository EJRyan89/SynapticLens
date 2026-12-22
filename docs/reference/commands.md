# SynapticLens — Commands and Operations

_**This document states how the tooling behaves now, not how it came to.** `CLAUDE.md` carries the commands
themselves, because those are wanted in every session; this carries what each one does, what it costs, and the
traps that each cost a debugging round to find. A new fact goes in the section that owns its subject. History is
`git log`, and a dated decision is `docs/adr/`._

## The commands themselves

The backend build/test lines and the `check.ps1` invocations stay in the root `CLAUDE.md`, because every
session runs them. These are the rest.

Frontend — run from `app/`:

```sh
npm install
npm run build          # vite build
npm run typecheck      # tsc (strict): the renderer, the smoke suite, and electron/*.cjs from their JSDoc — gated in CI
npm run lint           # eslint (renderer ts/tsx + js, scripts/*.mjs, electron/*.cjs) — gated in CI
npm run i18n:check     # both directions: every t() key resolves, and every catalog key is reached — gated in CI
npm test               # vitest run — the renderer suite (src/**); the smoke suite is a separate runner, below
npx vitest run src/__tests__/MessageFeed.test.jsx   # one file
npx vitest run -t "ring-buffer"                     # one test by name
```

**Coverage gates on both sides, and rides along with the test run that already happens** — there is no separate
coverage group or job. The frontend runs `npm run test:coverage` instead of `npm test`; the backend merges its
per-project reports and checks the union. One suite run each, not two.

```sh
npm run test:coverage  # vitest + v8, against the thresholds in vite.config.js
```

Dev run: `npm start` (from repo root or `app/`) builds the backend if needed, starts Vite on an OS-assigned
port, and launches Electron pointed at it. `npm run start:debug` adds the main-process inspector on `:9229`.
The renderer only runs inside Electron — a plain browser lacks the `window.synapticLens` bridge.

Package the app (from `app/`): `npm run package`, which runs `scripts/package.ps1` — the source of truth. It
packages for the host, and verifies its own output rather than exiting 0 on a build that produced nothing
useful.

## Checks

**Which checks gate is stated once, in `CONTRIBUTING.md` §6, and that statement is itself gated** —
`app/scripts/check-gate-inventory.mjs` (inside `docs:check`) reads the groups, the default set and the advisory
steps back out of `check.ps1` and fails when the table disagrees. So do not restate the group list anywhere,
including here: a doc that only mentions a group is held to the group being real, nothing more. Three docs had
already drifted into calling a blocking check advisory before this existed.

**The mutation group ends on two checks of its own, and both can fail a run Stryker was happy with.** It sets
`SYNAPTICLENS_GENERATED_DOCS_READONLY` for the Stryker child process, so a test that regenerates a tracked file
reports drift instead of rewriting it under a mutant, and then compares tracked files before and after —
`mutation left the working tree alone` fails naming anything that changed, and tells you to discard it. On the
whole-codebase run it also fails when the number of mutants Stryker could not compile rises above the pinned
ceiling, because each one costs its whole method's mutants and the score says nothing about it; the diff run
reports that count as a finding rather than failing. `design.md` carries the figures and
`coding-guidelines.md` the two source shapes that cause it.

**`-Since` and `-ToolProbe` are refused together rather than ranked.** Both scope the `mutation` group and they
ask different questions — whether a test would have caught what was just written, and whether Stryker still runs
at all — so preferring one silently would make a run mean something other than what was asked for. `design.md`
contrasts the three mutation invocations; this is the only trap in invoking them.

**One run at a time, per repository — enforced, not asked for.** `check.ps1` writes fixed paths in the repo root
(`inspectcode.sarif`, `jscpd-report/jscpd-report.json`, `gitleaks.sarif`, `TestResults/`) and reads its verdicts
back out of them, so two concurrent runs in one checkout share those files — which deadlocked InspectCode for two
hours once, and could let one run pass on the other's report. A second run exits 1 immediately rather than
interleaving. The lock is an exclusive handle on `.check-lock`, so it cannot outlive its owner and there is no
staleness heuristic to get wrong. **It lives in the common git directory, not the repo root**, so it spans every
*worktree* as well: the report paths are per-directory and would not collide, and so is InspectCode's *solution*
cache — **it is the *shell* cache the worktrees share.** Both live under
`%LOCALAPPDATA%\JetBrains\Transient\InspectCode\v<tool version>\`, and the two are keyed differently:
`SolutionCaches\_SynapticLens.<solution path hash>.NN` is one per checkout, so every worktree ever analysed
leaves its own, while `ShellCaches\Shell` is keyed by tool version alone. Each store is a LevelDB with its own
`Db\LOCK`, which is the handle that once wedged for two hours. A second independent clone still evades the
lock — these caches are per-user, and this scope is chosen for the worktree model in
`.claude/skills/orchestrate/SKILL.md`.

**A `.NN` suffix is a concurrent instance, not a version.** A run that finds a store's `LOCK` held makes its own
copy alongside (`…\_SynapticLens.<hash>.01`, `ShellCaches\Shell.00`) rather than blocking, so contention here
surfaces as a cold cache and a growing pile of stores rather than as an error anyone sees.

**When InspectCode reports a finding that is not there, its solution cache is the first suspect.** It can
outlive a nullability change: after `GenerateRequest.Spec` became `GenerationSpec?` (2026-09-16), two full runs and a
`-Group deadcode` run all reported `ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract` on the
endpoint's `req.Spec is null`, while the same analysis against an empty `--caches-home` found nothing. **Delete
that checkout's `SolutionCaches\_SynapticLens.<hash>.NN` folder and run again** — the cache is keyed by solution
path, so the one to remove is that worktree's, and no other checkout is affected. Nothing in the gate's own
output suggests the cache, which is why the natural response is to change correct code; a fresh `--caches-home`
per run is the rejected alternative, since it pays InspectCode's cold cost on every run to remove a fault seen
once.

**`-Group smoke` is exempt from that lock and not from the checkout one below**, which is what the two scopes
are for: it runs none of those tools, its outputs are per-directory and its certificate is per-run, so it is
the one group that can go beside a gating run in *another* worktree — worth having, since it is also the
slowest.

### The checkout lock, which every run takes

**A second `.checkout-lock` sits in the working tree, and nothing is exempt from it.** Runs in one checkout
share `app/node_modules`, `bin/`, `obj/` and the report files, and the sharp edge is the first: smoke's
packaging step runs `npm ci`, and **`npm ci` removes `node_modules` before it repopulates**. A step that
*launches* inside that window finds no tool at all — measured 2026-09-22, one `npm ci` fired mid-run failed
`typecheck`, `test (with coverage)` and `build` together with `'tsc' is not recognized`, `'vitest' is not
recognized` and `'vite' is not recognized`. That is the shape of a 2026-08-30 report of six frontend steps
failing while every backend step passed: backend reads none of it.

**Only a step that starts mid-install is affected**, since one already running holds what it loaded — which is
why this is rare, and why an end-to-end overlap does not reproduce on demand. Rare and confusing together is
what earns a lock: the first occurrence cost an investigation that could not even read the output.

Two worktrees are unaffected by each other, each having its own install — so the split keeps what the old
exemption was for and drops only the case that was never safe.

**Parallel sessions work in worktrees, off a hub checkout that stays on `main` and is never edited** — see that
same skill for the layout, the merge protocol, and the one machine-global resource still left (`.claude/launch.json`'s
pinned 5173, which cannot be dynamic because the preview tool must be told a port before the server exists).
`npm start` is *not* in that category: it takes an OS-assigned port. `npm run fleet` surveys every worktree:
branch, state, ahead/behind `main`, dirty count.

```sh
npm run worktree -- feat/<name>       # from the hub or any worktree: .claude/worktrees/feat-<name>, from main
npm run fleet                         # one row per worktree; a nested tree's edits are its own row's dirt
```

**`npm run worktree` refuses while the hub does not ignore `.claude/worktrees/`**, and needs no install — it
uses node's builtins only, because it runs in checkouts that have none.

### What a failed run leaves behind

**A failing step's output is written to `check-logs/<step>.log`; a green run leaves nothing.** The last file goes
with the run that passes, so the directory's existence is itself the signal that something failed. It is
gitignored, and CI needs no upload for it — a runner's job log already keeps every line, where a terminal's
scrollback does not, and scrollback is where three investigations lost their evidence.

Each log holds the step's native stdout and stderr, its exit code, and any diagnosis the step produced. **It
does not hold `check.ps1`'s own `Write-Host` commentary**, and that is the deliberate half of the trade: the
capture merges stderr into the pipeline and leaves the information stream alone, because merging *every* stream
turns each `Write-Host` into an `InformationRecord` — which costs all 43 steps their colour and interleaves
stdout and stderr out of order. Measured 2026-09-22. A diagnosis that must appear in the log therefore *returns*
its lines rather than printing them, and `Invoke-Step` both colours them and appends them; `Show-ZeroFilledArtifacts`
is the worked example.

**A failed `build (Release)` or `test (with coverage)` also reports zero-filled build artifacts by name.** An
interrupted run can leave `bin/`/`obj/` files NUL-filled, and the resulting `MSB4018` / `'0x00' is an invalid
start of a value` names a project the branch never touched, so it reads as a compile error — diagnosing it once
cost two full gate runs. The scan runs only after such a step has already failed, because catching it up front
would mean opening every artifact in the tree on every run. The remedy it prints is to delete `bin/` and `obj/`
under `src/` and `tests/` in that checkout.

### The MSBuild node pool is emptied before every backend run

A gate run leaves **~17** `nodeReuse` processes alive when it exits, and they outlive it by design, holding live
handles on generated `obj/` content — across a worktree boundary, minutes later. So `dotnet build-server
shutdown` is the backend group's first step: a run never builds through nodes another checkout left behind, and
the handles that would stop a `git worktree remove` are released. **It costs little**: a cold pool builds a
little slower than a warm one, a small fraction of the run. Unconditional rather than a switch, because a switch
is only passed by someone who already suspects the pool, and a stale pool fails nothing visibly. In CI it costs
nothing: every job starts on a fresh runner with an empty pool.

`dotnet build-server shutdown` is also the first thing to try when `git worktree remove` refuses with
`Permission denied` or `Device or resource busy` — that is the same pool, holding the same handles.

### A format step that fails on a branch with no C# changes

**Corrupted `obj/` content is the cheaper cause to rule out first.** A zero-filled `obj/project.assets.json`
made `format: style` report 16 bogus `IDE0005` findings on a branch with no C# changes (observed 2026-09-22) —
findings, not a crash. The zero-fill scan is attached only to `build (Release)` and `test (with coverage)`, so
when a format step reports findings on a clean diff, look for NUL-filled files under `bin/` and `obj/`, and
delete both under `src/` and `tests/` to recover.

**An exit of `-1073741819` with no output at all is a native crash, not a verdict** — `0xC0000005`, an access
violation, and the formatter prints nothing before it dies. Four happened on the development machine between
2026-07-26 and 2026-09-04, two in each format step, and they were the machine rather than the toolchain: the
2026-08-27 and 2026-09-04 crashes each fell on a day the System log recorded a fatal hardware error
(`WHEA-Logger` event 1), the July pair each within three days of one (a bugcheck on 2026-07-27, a fatal error
on 2026-07-28), and a test host crashed
the same way inside the runtime on 2026-08-21, a third such day. None has followed since the fatal errors
stopped on 2026-09-08. So the first place to look is the System log, not the toolchain:

```powershell
Get-WinEvent -FilterHashtable @{ LogName='System'; ProviderName='Microsoft-Windows-WHEA-Logger'; Id=1 } -MaxEvents 5
```

**A gate run started from an agent session leaves no crash record of its own.** The session's CLI runs with
`SEM_NOGPFAULTERRORBOX` set, and a process inherits its parent's error mode, so every `dotnet` a gate run starts
has Windows Error Reporting switched off: no `Application Error` or `.NET Runtime` event, and no dump whatever
`LocalDumps` says. Measured 2026-09-30: `GetErrorMode` returns `0x8003` in an agent's shell and its children,
and Explorer does not carry the flag. `check-logs/` then holds the exit code and nothing else, so a crash that
has to be explained is reproduced from a shell outside the session. Capturing a dump from inside the gate —
`DOTNET_DbgEnableMiniDump` on the format steps — is the reachable alternative and is not worth carrying, because
the crashes it would have explained were the hardware's.

### Exploring the property tests

The property tests (`design.md`, *Property-based tests*) replay a fixed set of generated cases in every gating
run, so they never find anything new there by design. Finding something new is a local run with
`SYNAPTICLENS_FUZZ=explore`, which gives each property CsCheck's random search for a minute and shrinks whatever
it finds:

```powershell
$env:SYNAPTICLENS_FUZZ = 'explore'
dotnet test tests/SynapticLens.Hl7.Core.Tests --filter "FullyQualifiedName~AdversarialInputTests|FullyQualifiedName~PropertyTests"
dotnet test tests/SynapticLens.Hl7.Receiver.Tests --filter "FullyQualifiedName~AdversarialInputTests"
```

A gating failure names its case and the seed that replays it; `SYNAPTICLENS_FUZZ_SEED=<seed>` runs that case
first and then searches for a smaller one. **Clear both variables before a gating run** — either one turns the
fixed replay into a search, and a search is not the gate. What a search finds is fixed at its cause and kept as a
named test beside the property, which is how the gate learns it.

### The soak harness

`tools/SynapticLens.Soak` runs the real Api under sustained load and reports what it does to it: memory over
time, delivery, acknowledgements and send jitter. It is built by every gate and run by hand, because what it
measures is wall-clock behaviour that no test here may assert on (`design.md`, *Soak harness*).

```powershell
dotnet build SynapticLens.slnx
dotnet run --project tools/SynapticLens.Soak -- --minutes 30 --streams 4 --receivers 2 --rate 50 --out soak.md
```

**Measure the packaged layout, not the dev build.** A dev build has no worker beside the Api, so every stream
runs in-process however fast it is; the report says which it was. Publish the Api and the worker into one folder
the way `package.ps1` does, and pass that Api with `--api`:

```powershell
dotnet publish src/SynapticLens.Api -c Release -r win-x64 --self-contained -o $env:TEMP\soak-api
dotnet publish src/SynapticLens.Hl7.Worker -c Release -r win-x64 --self-contained -o $env:TEMP\soak-api
dotnet run --project tools/SynapticLens.Soak -- --api $env:TEMP\soak-api\SynapticLens.Api.exe --minutes 30 --streams 8 --rate 500 --slow-client --out soak.md
```

Publishing to its own folder also leaves the build output free, so the tree can be rebuilt while a soak runs.
**A soak wants the machine to itself**: the workers are found by name, so another running copy of the app is
counted, and anything else busy on the machine shows up as jitter. `--slow-client` adds a hub subscriber that
stalls for a second per batch, which is what a busy renderer looks like to the Api. Ctrl+C ends the run early,
still writes the report, and kills the Api and its workers.

## Coverage

**The thresholds are stated only in the file each runner reads** — `app/vite.config.js` for the frontend's four,
`scripts/check.ps1`'s backend group for the backend's two — and deliberately nowhere else, because repeating
them across the docs makes every adjustment a multi-file edit whose copies drift. Each sits about two points
under its measured figure, so a refactor that moves a branch does not fail a build for no defect.

**The mutation floor is the one deliberate exception, and it is gated for it.** `design.md` restates both it and
the diff run's `--break-at` override because the contrast between the two runs is that section's whole argument,
and `app/scripts/check-mutation-floor.mjs` (inside `docs:check`) fails when either copy stops matching its
source — or when the section stops stating one. **A copy that earns its place gets pinned**; the coverage
numbers earn nothing by being repeated, which is why they are not.

**The backend figure must be merged before it means anything.** `--collect:"XPlat Code Coverage"` writes one
report per test project, each covering every assembly that project loaded, so the nine double-count shared code:
the union reads 65.3% lines against a naive sum's 44.4%. `TestResults/` is therefore cleared before each run —
`--collect` never removes old GUID directories, and this checkout had 1,971 reports going back weeks, which a
merge would have read as current.

**The same step writes a `.trx` per test project into `TestResults/`**, and it is the only record of a failed
test's message: the console summary names the test and drops the rest. For an intermittent failure it is the
whole diagnosis, since a rerun passes. It survives until the next run clears the directory, and CI uploads it in
the `backend-coverage` artifact whether the run passed or not.

### CodeQL

```sh
pwsh -NoProfile -File scripts/check.ps1 -Group codeql
CODEQL_CLI=/path/to/codeql/codeql pwsh -NoProfile -File scripts/check.ps1 -Group codeql   # a CLI not on PATH
```

**The CLI is not a pinned dependency of this repository.** CI gets it from `setup-codeql`, whose version follows
the pinned `github/codeql-action` SHA; locally, install it or unpack a CodeQL bundle from that action's releases
and name the binary in `CODEQL_CLI`. Without one the group prints a loud skip, the way `secrets` does without
gitleaks; in CI the same absence fails the run.

**It rebuilds the whole solution, non-incrementally, with no build servers**, because C# is extracted by tracing
the compiler and a project MSBuild considers up to date is never compiled, and so never extracted. Expect it to
cost a full Release build plus the analysis. The databases go in a temporary directory and are removed when the
run ends; the two `codeql-<language>.sarif` files stay in the repo root, ignored like the other reports, and the
run prints each one's result count by rule.

**On an Apple Silicon Mac the C# half needs Rosetta 2.** The macOS bundle's C# extractor is an x86-64 binary:
without Rosetta the build succeeds, the tracer sees every compile, the extractor fails to start for each one,
and CodeQL reports only that it saw C# it could not process. The group's failure output names the cause. The
JavaScript/TypeScript half runs natively.

**C# runs more than the default suite**: `.github/codeql/csharp-queries` beside it and the model pack
`.github/codeql/csharp-models` under both, without which the C# half has no network source and no file sink to
connect. `design.md` has why; a row that names a renamed member fails `CodeQLModelsNameRealMembersTests`.

**A result never fails the run** — only an analysis that cannot run does. Results are triaged as code-scanning
alerts from the weekly Monitoring run; `design.md` has why.

## Advisory steps

**Every advisory step must say why it cannot fail.** `-Advisory` in `check.ps1` takes the reason as its
argument (a `[string]`, so a bare `-Advisory` is a binder error), and the reason is printed in the findings
block and appended to the CI run summary. Say *Ends when: …* where a condition exists, or *permanent by policy*
where it does not — the security steps are the latter.

## Duplication, dead code and prose

**Accessibility is part of the gated `npm run lint`, and copy-paste duplication is gated at zero**
(`check.ps1 -Group duplication`, in the default set). jscpd only *reports*: `.jscpd.json` sets threshold 100 deliberately, and the verdict is the clone
count read from its JSON, filtered by a named allow-list in `check.ps1` carrying a reason per entry. The allowed
pairs are interface-conformance *shape* — two implementations of one contract — never duplicated logic; the
generated `app/src/api/schema.d.ts` is in `.jscpd.json`'s `ignore`, as build output is. **The group opens with
`check-jscpd-limits.mjs`**, which fails when a file the scan reads is over `.jscpd.json`'s `maxLines` or
`maxSize`: jscpd skips such a file silently.
jscpd covers **both** `src` and `app/src`, so this gates backend and frontend alike; `tests/` is deliberately
unscanned, because test code prefers explicitness over DRY.)

**The group installs before it scans.** jscpd is a pinned `app/` devDependency reached through
`npm run duplication`, so the group opens with the same conditional `npm ci` the `docs` and `deadcode` groups
carry: nothing where `node_modules` is present, a full install where it is not — a fresh worktree, or a runner.
**That install is the group's cost, and the scan is not**: jscpd itself is quick over the whole tree. What the
install costs depends on the npm cache and belongs to whoever is asking — time it there rather than reading a
figure here.

**Dead code is gated at zero too** — `check.ps1 -Group deadcode`, in the default set, holding both
`dotnet jb inspectcode` (the solution) and `npm run knip` (`app/`). Grouped by concern rather than language.
InspectCode is the slowest step of a local default run; in CI it is its own job and so adds no pipeline
wall-clock. InspectCode's whole-solution suppressions live in `SynapticLens.slnx.DotSettings`,
one entry per rule with its reason; knip's exceptions are in `app/knip.jsonc`.

**Prose has its own group, because a documentation-only pull request runs that one and nothing else.**
`check.ps1 -Group docs` holds `docs:check` and the grep that keeps a skill's or a script's `npx` calls pinned
(with its own self-check, which plants a bare call and a pinned one); `ci.yml` reads
the diff and skips Backend, Frontend, Dead Code, Mutation and Smoke when every changed path is Markdown. Three
things follow, and each is enforced rather than remembered:

- **A step belongs to the group whose subject it validates**, not the one whose toolchain it borrows — which is
  why two text greps moved out of `backend` and `frontend`. `app/scripts/check-docs-scope.mjs` (in the `parity`
  group, so it always runs) fails the build if one is moved back, or if no unconditional job invokes
  `-Group docs` any more.
- **Markdown another group reads is not documentation-only.** `app/scripts/lib/changed-scope.mjs` subtracts two
  paths by the gate that owns them: anything under `app/`, because Prettier formats Markdown and `format:check`
  covers that tree, and `docs/reference/conformance-traceability.md`, because the conformance suite regenerates
  and diffs it. A third such file is a third line there; the question to ask is "does another group read this".
- **This group is a step in `Repository Scans`, not a job.** That job never skips, which is the property that
  matters; a dedicated job would cost a rounded-up billed minute on every pull request and a ninth required
  status check, for work that is not on the critical path.

## Functional smoke test

**Functional smoke test** (`app/smoke/`, Playwright driving the **packaged** app) — its own group, not in the
gating set:

```sh
pwsh -NoProfile -File scripts/check.ps1 -Group smoke   # packages, then runs the suite
```

In CI, `smoke.yml` runs that same group on Windows and Linux for every pull request. **The macOS job runs only on
request**, because macOS minutes bill at roughly ten times the Linux rate. Dispatch it against a branch that
touches packaging, the Electron shell or the certificate source:

```sh
gh workflow run smoke.yml --ref <branch> -f macos=true   # Windows, Linux and macOS
```

**On a Mac, smoke runs on a runner, never locally.** Every run packages a newly ad-hoc-signed bundle. On its
first launch, each worker's Chromium asks the login keychain for the `synapticlens Safe Storage` item. macOS
sees a new signature as a new application, so it shows a password prompt every time. An unattended session
stalls on it. A pending prompt also holds the cookie store, so the first live-feed flows fail waiting on their
WebSocket, which looks like a product bug and is not one. The `macos-latest` runner does not prompt. So on a
Mac, push and let the pull request's Windows and Linux jobs run, or dispatch the workflow against the branch,
adding `-f macos=true` when the change is one a macOS job should see. Windows and Linux hosts have no such
prompt, and run the group locally as above.

A dispatch without `-f macos=true` runs Windows and Linux only, as a pull request does.

Answers only "does the built product still work" — never a second conformance suite. Things to know before
touching it, each of which cost a debugging round to find:

- **Flows are partnered pairs**: `producer → medium → consumer`, asserting identity (MSH-10 control ids) survives
  the round trip. `pairs/pair.ts` names no transport/port/page/workspace, and `drivers/` holds one UI driver per
  component — so **a new module pair is a new instance under `pairs/`, not a new harness**.
  **`pairs/` also holds flows that are not pairs**, and they say so in their own header: `stream-lifecycle`
  asserts on reported state rather than identity, `validator-finding-navigation` on what a screen reveals, and
  `session-restore` on what a quit and a start leave behind — the fixture's `relaunch()` quits the app (so
  `before-quit` runs) and starts it again on the same isolated profile, and waits for the document rather than the
  landing page, because a restored tab replaces that.
  The bar for one of those is that the defect it catches is invisible to a unit test over the same code — a
  button that does nothing while everything around it renders correctly.
  **One driver per component means the component, not the workspace.** `SourceLibraryPanel` is shared, so
  `drivers/sourceLibrary.ts` drives it and both the Simulator and Validator flows compose that with their own
  workspace's driver. If you find yourself importing one workspace's driver from another workspace's flow, that
  is the signal to move it rather than to reach across.
  **A finding's field path is named by its text, not its `title`.** Text content wins the accessible-name
  computation, so the control is `getByRole('button', { name: 'MSH.9', exact: true })` — and the seeded fixture is
  two messages sharing every defect, so each path appears twice and needs `.first()` or strict mode fails.
- **Isolation is via `LOCALAPPDATA`**, which `electron/main.cjs` derives its config dir from. Each test gets a
  fresh temp config + message library, so the fixture is *seeded into the library folder* and **no native file
  dialog is ever automated**.
- **The launch inherits the developer's shell, minus `ELECTRON_RENDERER_URL`.** A test that needs a variable set
  says so with `test.use({ appEnv: … })` rather than relying on what happens to be exported — `security.spec.ts`
  does exactly that to prove the packaged app ignores the variable.
- **Scope every selector to the workspace panel.** `WorkspaceHost` keeps inactive tabs mounted under
  `display: none`, so an unscoped `getByTestId` matches hidden tabs and trips strict mode.
- **Selector text comes from the app's own en catalog** via `fixtures/labels.ts` — never hardcode English.
- **The accessibility and keyboard flows can be run on their own** once the app is packaged (the group packages
  it), which is the loop for fixing what they find:

  ```powershell
  npx --prefix app playwright test -c app/smoke/playwright.config.ts accessibility keyboard
  ```

  An axe failure names its screen, then lists each offending element: the rule and its impact, the selector, axe's
  one-line summary of what is wrong, and the rule's explanation URL. Fix it in the component; the driver accepts no
  exclusions. A keyboard failure names the Tab stop that showed no focus, or the key press that let focus leave a
  dialog.
- **`failure-paths` kills the app's own API mid-test**, found as a descendant of the process Playwright launched
  (`drivers/backend.ts`) — by ancestry, never by name, because the other worker's API has the same name. Run it
  alone the same way (`… playwright.config.ts failure-paths`). A failure saying it found no API process means the
  process tree changed shape: on Windows the launched pid is a launcher and the API is a grandchild, so a search of
  direct children finds nothing.
- **The loop is not sufficient on its own.** Simulator and Receiver share a codec, so a symmetric framing
  defect passes the loop; the independent peers are what catch it (verified by planting exactly that). There is
  **one peer per transport** — `node:net` for MLLP, `node:dgram` for UDP, `node:http` for HTTP, `node:tls` for
  TLS — because framing is what differs and sharing it would defeat the point. Only the HL7 text handling
  (`fixtures/hl7Text.ts`) and, for the two stream peers, the MLLP framing (`fixtures/mllpFraming.ts`) are
  shared: TLS is the case that rule does not cover, being MLLP byte-for-byte over an encrypted socket, so
  duplicating the deframer for it would copy the one part most worth getting right once. The MLLP peer is
  bidirectional; UDP and HTTP are peer-only in both directions, with no app↔app loop, deliberately.
- **On Windows the TLS flows install a certificate into your `CurrentUser\My` store, and there it is
  unavoidable.** `WindowsCertificateStore` — the source chosen on Windows, which is what the packaged app under
  test runs — reads the *OS* store by thumbprint, so `LOCALAPPDATA` isolation cannot reach it. Every unit test
  substitutes the source away, which is why nothing else covers the path the UI uses.
  **On Linux none of that applies, and the Linux job is the shorter path**: the app reads a directory of PEM
  files inside the per-test config directory, so the certificate is minted in process with `selfsigned`, written
  as a file, and removed with the directory — no store, no `certificateLock`, no reaper. Which platform does
  what lives in `SmokeCertificates.install`/`dispose`, so no caller carries the branch. **Isolation itself is
  per-platform too**: `LOCALAPPDATA` on Windows, `--user-data-dir` elsewhere, because that is the knob
  `app.getPath('userData')` reads and `main.cjs` only consults `LOCALAPPDATA` on Windows. The certificate is short-lived and **its subject is unique per
  worker** — the family name `SynapticLens-Smoke-Test` plus a pid-and-random suffix, read from
  `certificates.subject` rather than from a module constant. That is what lets two runs coexist: teardown
  removes **its own thumbprint**, never a subject match, and startup reaps only family certificates that have
  **already expired** — provably nobody's live certificate, since every one is minted a day out. A Playwright
  timeout kills the process before any `finally` runs, at any scope, which is why the reap exists at all and
  why the fixture is **worker-scoped** (one install per worker, not per test: per test, the install was nearly
  half the suite). The peer *pins* it, so an app ignoring the selected certificate fails rather than
  passing.
- **The store is the one resource this suite cannot isolate, and a unique subject was never what made it
  safe.** A distinct subject stops two workers *selecting* or *sweeping* each other's certificate; it does
  nothing about two processes writing `Cert:\CurrentUser\My` at the same moment, which is a property of the
  store rather than of any name in it. Conflating the two is what made the first parallel suite pass eleven
  times locally and fail on its first `windows-latest` run with `New-SelfSignedCertificate: Access is denied`.
  Every store mutation — mint, sweep and teardown removal — therefore goes through **`fixtures/certificateLock.ts`**,
  a `proper-lockfile` mutex scoped to `tmpdir()` because that is per-user exactly as the store is. It spans
  every worker of every run in every worktree, which is wider than the parallel-worker problem and deliberately
  so: **two `-Group smoke` runs contend on the store for the same reason two workers do**, and the docs used to
  say that was impossible. The suite runs **`fullyParallel`, two workers**, and that **buys local time, not CI
  time**: about a third off the suite back to back on one machine, against serial and parallel runs on
  `windows-latest` that overlap, with runner variance the larger term. Worth having for the run a
  person waits for; not a pipeline optimisation, and not to be defended as one.
  `check.ps1 -Group smoke` stays exempt from the single-run lock, now because this one spans a few
  seconds of certificate work rather than a seven-minute suite.
  **The critical section must stay non-blocking.** `proper-lockfile` keeps a held lock alive by touching its
  mtime on a timer, and a `setTimeout` cannot fire while the event loop is blocked — so `certificates.ts`
  shells out with `execFile`, never `execFileSync`. A synchronous call long enough to matter would age the
  lock out from under its own holder and admit a second worker, which is the failure the lock exists to
  prevent. This is the kind of defect every gate passes, so it is in `code-review.md` too.
- **Assert the response when the response is the defect.** A click fires the request and returns, so a UI-only
  flow cannot see a start that never comes back. The Server-role flow starts through the API back door for
  exactly that reason; the Start button is covered by the Client-role flows sharing its code path.
- Vitest's default glob would collect `smoke/**/*.spec.ts`, so `vite.config.js` pins `include` to `src/**`.

## Agent environments

**A cloud agent container is provisioned by `scripts/agent-setup.sh`, and every runtime reaches it through a
one-line wrapper.** It installs what the default gating set needs on Linux — `pwsh` from Microsoft's apt feed,
the SDK `global.json` pins (through `dotnet-install.sh`, resolved as CI's `setup-dotnet` resolves it), the Node
major `app/.nvmrc` names, and `app/node_modules` when absent — and CI's gating jobs run on `ubuntu-latest`, so a
container it has provisioned runs what CI runs. Every step checks before it installs, so running it again is
cheap and a second wrapper in the same environment finds nothing to do. It ends with a summary of what is ready
and what is missing, naming the checks a missing tool costs and, for a failed download, the host and what it
returned. An egress proxy answers 403 both for a host outside its allowlist and for one that does not exist, so
the summary suggests the network settings rather than asserting them as the cause.

| Runtime | Wrapper | Tracked |
|---|---|---|
| Claude Code | A `SessionStart` hook in `.claude/settings.json`, guarded on `CLAUDE_CODE_REMOTE` so a local session never runs it | Yes |
| Copilot | The `copilot-setup-steps` job in `.github/workflows/copilot-setup-steps.yml`, after the same `setup-dotnet` and `setup-node` actions CI uses | Yes |
| Codex | The environment's setup script, set to `bash scripts/agent-setup.sh` in Codex's own settings | No |

`check-ai-config.mjs` (inside `docs:check`) fails when either tracked wrapper stops running the script. Codex's
wrapper lives in its web settings, out of any gate's reach, which is why it is one line with nothing in it to
drift.

**The same file turns Claude Code's attribution off, and it has to be this file.** The repository carries no
AI-attribution lines, and Claude Code adds three unless told not to: a `Co-Authored-By` commit trailer, a line in
each pull request description, and the claude.ai session link a cloud session puts on its commits. `attribution`
in `.claude/settings.json` sets `commit` and `pr` to empty strings and `sessionUrl` to `false`. **Leaving it to
each person's user-level settings is the natural place and the wrong one**: a cloud session starts in a fresh
container that never sees them, and neither does a contributor's machine, so every such session falls back to
the default and adds the lines. `check-ai-config.mjs` fails when any of the three values changes. No setting
reaches an issue or a comment, or Codex, which is why the root `CLAUDE.md` states the rule in prose as well.

**What each runtime's network allows decides what it can install.** Codex's setup phase has open internet.
Claude Code applies the environment's network policy to the hook as well, and `dotnet-install.sh` comes from
`dot.net` and downloads from `builds.dotnet.microsoft.com` — neither is on the default allowlist, so the
environment needs both added before the backend, deadcode and mutation groups can run there. The summary says so
when they are refused.

**Out of reach in any agent container:** gitleaks, which the secrets group needs and `check.ps1` skips with a
note when it is absent; the smoke suite, which packages the app; and everything that needs Windows or macOS —
the release build and those platforms' smoke jobs. A session that cannot run a check says so rather than
reporting it green.

## Dev run

Dev run: `npm start` (from repo root or `app/`) — `app/scripts/dev.mjs` builds the backend if needed, starts Vite, and launches Electron pointed at it. (`npm run dev` is Vite-only; `npm run electron` runs Electron alone.) **Vite's port is OS-assigned by default**, so several worktrees can run the app at once; the launcher prints which port it got and passes it to Electron as `ELECTRON_RENDERER_URL`. Pin it with `npm start -- --port 5210` or `SYNAPTICLENS_DEV_PORT=5210` when you want a stable URL — an invalid value is rejected rather than falling back, because a dev server silently on the wrong port is the failure this replaced. `--strictPort` is still passed: Vite's own default is to step to the *next* free port, which would leave Electron pointed at whatever holds the original — plausibly another worktree's app, looking entirely correct. `npm run start:debug` is the same launch with the Electron main-process inspector on `:9229`; debug by **attaching** to it (VS Code "Attach to Electron main", or the one-keypress "Debug SynapticLens (desktop)"), never via a JS-debug *launch* + `autoAttachChildProcesses` (injects `NODE_OPTIONS` into the renderer → blank window). The renderer only runs inside Electron — a plain browser lacks the `window.synapticLens` bridge (backend port, settings, dialogs).

**Driving the UI from a browser instead of Electron takes four steps, and three of them are not guessable.** Worth
knowing because the preview tooling drives a browser, not an Electron window, so this is the only way to
*automate* a click. (1) Start the API yourself; **`--urls` will not pin its port** — it binds dynamically by
design and announces the result as `SYNAPTICLENS_LISTENING <port>`, which is what the Electron main process
reads. **The API stops when its stdin ends** (it is how it learns its parent died), so from a non-interactive
shell, where stdin is already at its end, start it with stdin held open — `sleep infinity | dotnet run --project
src/SynapticLens.Api` — or it exits at once, logging why. (2) `api/http.ts` falls back to `VITE_API_PORT`, then to **5080**, so put the real port in an
`.env.local` inside `app/` (gitignored by `*.local`, which is also why `docs:check` will not let that path be
written out in full) before starting Vite. (2a) **Copy `SYNAPTICLENS_TOKEN` from that same output into
`VITE_API_TOKEN` beside it** — every request needs it and the API mints a new one per launch, so this is redone
on each restart. Without it every call is a 401 and the UI looks broken rather than unconfigured. There is
deliberately no way to pin the token on the server side: a variable naming one would let the API run
with a weak or shared value that anything reading the environment could read. (3) The library panel reads
`hl7.simulator.libraryPath` from settings, which in a browser falls back to the `synapticlens.settings`
localStorage key — seed it and reload, or the source list is empty with no explanation.

## Packaging

Package the app (from `app/`): `npm run package` — runs `scripts/package.ps1` (the source of truth: publishes API + Worker self-contained into `publish/api`, then electron-builder → `app/release/`). Needs `pwsh` new enough for `$PSNativeCommandUseErrorActionPreference` (7.4+), which is what makes it **stop at the first failed native command** instead of running on into steps that cannot work — the script refuses to start rather than proceed without it. `check.ps1` deliberately does not do this: `Invoke-Step` checks `$LASTEXITCODE` by hand precisely because it must *continue* after a failure to run the remaining steps and report them. Linear pipeline versus result table, same hazard, opposite requirement.

**It packages for the host, and `-Runtime` defaults to the host because nothing else can work.** electron-builder is never told a platform — it reads the host and the matching `build.<os>` block — so Windows produces the NSIS installer plus `win-unpacked`, Linux produces `linux-unpacked` with the `dir` target and no installer, and an Apple Silicon Mac produces `mac-arm64/SynapticLens.app`, ad-hoc signed and not notarised. An Intel Mac is refused with an error, because `osx-x64` is not a declared RID. A `-Runtime` naming another platform publishes one platform's binaries into another's shell; it used to default to `win-x64` regardless of host, which made `-Group smoke` unrunnable on Linux and failed while *generating `openapi.json`*, because that step runs the built assembly and there is no `libhostpolicy.so` for `win-x64` there. **A packaging failure now skips the suite** rather than letting sixteen flows fail for want of an executable. **`package.ps1` verifies its own output per target rather than exiting 0 on a build that produced nothing useful**: the platform's artefact, and — the assertion worth having — that the resources directory's `api/` (`Contents/Resources/api` inside the macOS bundle) holds the apphosts under the exact names `apiLauncher.cjs` and `WorkerLauncherResolver` resolve, extensionless off Windows. A resolver that misses one falls back to a `dotnet` launcher needing a runtime the deployment does not ship, so "it packaged" and "it packaged something startable" are different facts. `smoke.yml`'s `Smoke Test (Linux)` job packages the Linux app and runs the flows against it. **`Smoke Test (macOS)` does the same for the macOS package, but only on request** — see the smoke section for how to dispatch it — so a pull request is not checked against it unless someone asks.

## Release

**A tagged release verifies before it publishes.** `release.yml` runs the full gating set against the pristine
checkout (*is this commit good?*), then syncs the version, then `check.ps1 -Group smoke` (*is this artefact
good?*). The smoke group calls `package.ps1` itself, so it **replaces** a separate package step rather than
adding one — and running after the version sync means the thing smoke-tested is the exact installer being
published. That is the `windows-installer` job, and it holds a read-only token. A second job, `publish`,
tag-gated and needing the first to succeed, checks nothing out: it downloads the `installer` artifact, attests
it and creates the GitHub Release, so the upload is the hand-over the release depends on. A failure stops the
publish; the upload is `if: always()` so a failed run stays diagnosable.

**Nothing the release packages is signed, and the log reads as if it were.** electron-builder logs `signing
with signtool.exe` at info level before it looks for a certificate and reports finding none only at debug
level, so the line appears on every unsigned build; a real signature adds a second line naming the
certificate. `Get-AuthenticodeSignature` reads `NotSigned` for the installer, `SynapticLens.exe`, the API
apphost and `elevate.exe`. When a certificate is wired in, pass `forceCodeSigning` from `release.yml` only
(`-c.win.forceCodeSigning=true`): `package.ps1` also runs in every pull request's smoke job, which has no
certificate, so the setting there would fail every pull request. And assert the signature on the artefact
(`Get-AuthenticodeSignature` reading `Valid`; `codesign --verify --deep --strict` and `spctl --assess` on
macOS) rather than trusting the builder's log.
**What the release does carry is build provenance, and only from a public repository.** `Attest build
provenance` signs an attestation for the installer and its `.sha256` under the workflow's own identity, and the
release notes then open with the command that checks one —
`gh attestation verify "SynapticLens Setup <version>.exe" --repo <owner>/<repo>`, which needs nothing but `gh`
signed in. The checksum on its own proves the download intact and nothing about where it came from, since it is
computed on the runner and attached to the same page. **The step is skipped on a private repository**, because
GitHub refuses attestations there short of Enterprise Cloud, and the notes then leave the command out. So the
step first executes on the first tagged release from a public repository, and
[`going-public.md`](going-public.md) lists checking that run.
**`contents: write`, `id-token: write` and `attestations: write` are on `publish` alone, because it runs no
project code.** A job granted `id-token: write` can mint an OIDC token from any of its steps, so in the job that
runs `npm ci` and the toolchain any dependency could sign provenance for bytes the workflow never built.
`check-workflow-rules.mjs` fails the build if a job holding one of those writes checks out, provisions a
toolchain or runs npm, node, dotnet or a project script, and if any write moves to workflow level.
**A manual dispatch is the build job without `publish`, and takes a `version` input to make that true.** Only
`publish` is tag-gated, so a dispatch stamps the version it is given, packages, smoke-tests and uploads — which
is what makes the release path rehearsable without cutting a release. The download, the attestation and the
publish are the part it leaves unexercised. **The version
resolves tag-first** (`github.ref_type == 'tag' && github.ref_name || inputs.version`) so the publishing path
never consults a context defined only for the other event, and it arrives through `env:` rather than
interpolated into the `run:` body, because a dispatch input pasted into a shell block is a script-injection
seam. A prerelease tag publishes as a prerelease — `gh release create` does not infer that from the tag name.
