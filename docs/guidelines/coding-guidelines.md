# Coding guidelines

_**These are the conventions as they stand, not how they got here.** Each rule is tagged **[gated]** where a tool
enforces it and **[convention]** where review does. A new rule goes in the section that owns its subject; the
change that introduced it is in `git log`. The gated-rule inventory is kept honest by `npm run docs:check`._

The single source of truth for **how we write code** in SynapticLens. `CLAUDE.md` and `CONTRIBUTING.md` carry
short summaries and link here; when they disagree with this file, this file wins.

Each rule is tagged **[gated]** (the build or CI fails on a violation — non-negotiable) or **[convention]**
(applied by review; no tool enforces it). When in doubt, run the commit checks — the build tells you.

---

## C# style

- **[gated] Explicit types over `var`; PascalCase (no snake_case); always braces** on `if`/`else`/`for`/`foreach`/
  `while`, even one-liners (`IDE0011`). Set in `.editorconfig` (`IDE0008`, `csharp_prefer_braces`, `IDE0011` all
  `warning`) with `EnforceCodeStyleInBuild` + `TreatWarningsAsErrors` in `Directory.Build.props`, so a stray `var`
  or a braceless `if` **fails the build**. Anonymous types still use `var` (not flagged). `dotnet format style`
  auto-fixes. CI also runs `dotnet format style --verify-no-changes` as an independent guard. The PascalCase half
  is two rules: `IDE1006` checks only a name's first character, so the "no snake_case" half is `CA1707`, set to
  `api_surface = all` so it reaches internal and private members, and on in test projects as everywhere else.
- **[convention] Spell identifiers out — `options`, not `opts`.** An abbreviation saves the writer a few
  characters and costs every later reader a guess, and the guess is worst where the short form is *nearly* a
  word. Not gated: no analyzer can tell a bad abbreviation from a good name, and a word list would argue with
  the domain more than it would help.
  **Domain vocabulary is not an abbreviation and stays as the standard writes it** — `msg`/`MsgType` is MSH-9,
  `len` in `Hl7Definitions` is a `JsonPropertyName` binding an imported table's own key, and renaming either
  would make the code disagree with the document it implements. The test is whether the short form is *ours*
  or *HL7's*.
- **[gated] Target-typed `new()`** when the type is apparent (`IDE0090`) and **collection expressions**
  (`IDE0028`/`IDE0300`/`IDE0301`/`IDE0303`/`IDE0304`/`IDE0305`, incl. spread `[.. x]`) — all `warning`, so a
  `new List<T>()` where `[]`/`new()` applies, or a `.ToList()` where `[.. x]` does, fails the build.
  `dotnet format style` auto-fixes most; a few (e.g. spread) need a manual tweak.
- **[gated] Whitespace and layout** (`IDE0055`). Brace placement, indentation, blank lines and `using` ordering
  are enforced at build time, not merely by a formatter you remember to run. `dotnet format style` auto-fixes.
- **[gated] Expression-bodied members wherever the member is a single expression** — methods, properties,
  indexers, accessors, constructors, operators, lambdas and local functions alike
  (`IDE0021`–`IDE0027`, `IDE0053`, `IDE0061`). Applied to every construct rather than a subset so the choice is
  not re-litigated per member kind. **[gated]** the `=>` goes at the start of the next line — signature on one
  line, then `    => impl;`, with any comment on the body above the arrow. No formatter decides arrow placement,
  so `ExpressionBodiesBreakBeforeTheArrowTests.cs` does, reading syntax trees so a lambda's arrow is never
  mistaken for a member's.
- **[gated] Namespaces match their folder** (`IDE0130` + `dotnet_style_namespace_match_folder`). Gated
  specifically because dependencies point one way (`Core` → `Hl7.Core` → domains → `Api`); a namespace that
  drifts from its folder hides which layer a type really sits in.
- **[convention] Guard clauses over conditional-wrapped bodies.** When a method's whole body would sit inside one
  `if`, invert it (`if (!cond) { return; }`) and keep the happy path at the top level. **`IDE0045`/`IDE0046` are
  deliberately `none`** — they rewrite `if`/`else` into ternaries, which is this rule in reverse.
- **[gated] No one-line `try`/`catch`/`finally`.** The guarded body and each handler get their own lines (an
  empty `catch (X) { }` may stay inline). The formatter's only lever (`csharp_preserve_single_line_blocks =
  false`) is a blanket rule that would reflow ~170 unrelated single-line blocks, so
  `TryAndCatchBodiesSpanLinesTests.cs` states the rule about exactly these three blocks instead.
- **[convention] No class primary constructors.** Records use positional params; non-record classes use an
  explicit constructor assigning to `private readonly` fields. Primary ctors fight the `#region` layout, the
  `readonly` discipline, and `_field` naming, and `CS9113` (unread param) would fail the build. `IDE0290` is
  `none` in `.editorconfig`.
- **[gated] Dead code and unused members** — unused `private` members (`IDE0051`/`IDE0052`), unused parameters
  (`IDE0060`), dead stores (`IDE0059`) and redundant lambdas (`IDE0200`) all fail the build. **`IDE0058` is
  deliberately `none`**: it flags every discarded return value (`StringBuilder.Append`, `ISet.Add`, fluent
  builders), which is idiomatic here, so it would be noise rather than signal.
- **Note on the two format guards.** `dotnet format style --verify-no-changes` catches naming violations
  (`IDE1006`) that the build does *not* surface for **local constants** — the build and the guard are not
  redundant with each other, so CI runs both.
- **[gated] A file that declares types declares one matching its name.** This is StyleCop's **SA1649**, not
  SA1402: it does not demand one type per file, only that the file be named after the type it is *about*.
  Satellites that exist to serve that type may sit beside it — `ScheduleExecutor.cs` keeps `ExecutorState` and
  `SentNotification`, `WorkspaceManager.cs` keeps `Workspace`. What it forbids is a type **no file name
  mentions**, because that is the one nobody can find; `Contracts.cs`, `Responses.cs`, `ReceiverModels.cs`,
  `Sinks.cs`, `Ack.cs` and `WorkerProtocol.cs` were each a bag of those. There is **no built-in Roslyn analyzer**
  for it — StyleCop is a separate package this repo does not take — so
  `Architecture.Tests/FileNamedAfterItsTypeTests` gates it instead. Detection is anchored at column 0, which is
  what keeps nested types (the twelve private records inside `IheMessageProfiles`) out of scope.

## Member layout (`#region`)

- **[gated]** Every type body groups members into regions, in this order (private-first, public-last):
  `Non-Public Data Members` (private/protected/internal fields, consts) → `Non-Public Properties/Methods`
  (private/protected/internal members) → `Public Interface` (public — constructors, events, properties, methods)
  → **`Test Methods`** (test classes only). All are present even when empty; each has one blank line after
  `#region` and one before `#endregion`. **Exempt:** enums, positional records with no `{ }` body, and
  top-level-statement/bodyless-class files; interfaces use a single `Public Interface` region.
- **[gated] `internal` files with the non-public members, not with the public surface.** `Public Interface` is
  what a consumer outside the assembly can call, and an internal member is not that — the gate rejects one there
  (`NoNonPublicMemberSitsInThePublicInterface`), as the existing internals already show:
  `UnframedExchange`'s methods and `EmbeddedJsonLines`' two readers sit in `Non-Public Properties/Methods` and
  `HttpTransport.ContentType` in `Non-Public Data Members`. An internal reached from a test is the member most
  likely to be filed as public, because the test makes it look like surface.
- **[gated] A test class keeps its `[Fact]`/`[Theory]` methods in `Test Methods`**, leaving `Public Interface`
  for constructors, `Dispose` and `MemberData` sources. Expect it to be **empty in most test classes** — only two
  in this repo have anything to put there — which is the point: an entry now reads as deliberate.
- **[gated] A private nested type does not belong in `Public Interface`.** Put it in
  `Non-Public Properties/Methods`, or give it its own file when it is a thing in its own right. This wording used
  to say nested types live in `Public Interface` without qualifying accessibility, which is exactly what let
  three private transport channels sit there unnoticed until they were extracted alongside `StreamChannel`, the
  sibling that always had its own file.
- **[gated] A type declares each region once.** A second copy is always a mistake, and an invisible one: the
  duplicate is usually the empty one, so it reads as the real region until you go looking for the members that
  should be in it. Eight files had drifted this way — five with an empty `Test Methods` ahead of the real one, and
  three where a region with content sat after the regions that should follow it, breaking the private-first order
  as well.
- All four rules are enforced by `Architecture.Tests/MembersSitInTheRightRegionTests`, which tracks regions with
  a **stack** — a nested type has its own regions, so anything that merely clears the current region on
  `#endregion` loses the outer context and silently stops checking. Two throwaway scripts written while scoping
  the rule failed in precisely that way, one under-reporting and one reporting a clean zero. The duplicate check
  keys on **indentation** for the same reason: a file's several top-level types, and a nested type inside one of
  them, each legitimately declare the same region names.

## XML documentation

- **[gated on the API contract surface only]** `GenerateDocumentationFile` is on everywhere (so `IDE0005` reports
  unused usings), and `Directory.Build.props` globally suppresses `CS1591` (missing-doc) — **except**
  `SynapticLens.Api.csproj`, which re-enables it via `<NoWarn>$(NoWarn.Replace(';CS1591',''))</NoWarn>`. So every
  public member in the Api project (endpoints, `Contracts.cs` DTOs, service records) **must** be documented or the
  build fails. On .NET 10 those summaries flow into `openapi.json` descriptions, so **doc edits to Api/contract
  types change `openapi.json`** — regenerate and commit it.
- **[convention]** Elsewhere docs are convention, not gated: document **interfaces as the single source of truth**
  and use `<inheritdoc/>` on implementations (see the codecs/sinks). Write the **contract** (units, nullability,
  exceptions, side-effects), not a restatement of the signature. Positional records need only a type `<summary>`
  to satisfy CS1591.
- **[gated]** Every `<summary>` spans **three lines** — `<summary>` and `</summary>` on their own lines,
  content between — even one-liners. **No *analyzer* covers this**, which is why it had drifted to 92 one-line
  summaries out of 591 before it was gated; `SummaryTagsSitOnTheirOwnLinesTests` reads the source and enforces
  it now. `<param>` and `<returns>` are idiomatically one line and deliberately not covered.
- **[gated] One `<summary>` per member.** A second one in the same doc comment is invisible — the compiler takes
  the first and tooling shows it — so the member below ends up described by someone else's text while its own doc
  sits stranded above it. Five members had this, each because a new member was inserted and its doc landed on the
  wrong side of the boundary; in four of them the *stranded* summary was the correct one, and reattaching it
  restored a doc rather than deleting a duplicate. Same test, and a doc comment is the contiguous run of `///`
  lines, so nothing else needs parsing.

## Comments (every language)

The prose docs already carry this rule — `CLAUDE.md` states "the project's current shape, not how it got
there", and `code-review.md` "a checklist, not a history… the reason appears only where the rule cannot be
applied without it". **Code comments were never held to it**, and drifted: `certificates.ts` reached 52%
comment lines, `ci.yml` 41%, `check.ps1` 39%.

- **[convention] Document the public surface; comment internals only where necessary.** A public member's doc
  is a contract and is expected — `CS1591` gates that on the Api project, and elsewhere the interface carries
  the doc with `<inheritdoc/>` on the implementations. **An internal member is the other way round: silence is
  the default and a comment has to earn its place** against the three tests below. The same reading applies to
  a `//` inside a method body.
- **[convention] A comment says how to use the code, or names a hazard an editor could trip.** Present tense,
  no dates, no measurements. *"Must stay asynchronous — a timer cannot fire while the event loop is blocked"*
  is a comment. *"Measured 2026-08-23: c=2 510s, c=4 303s"* is not; it is a decision record.
- **[convention] Dated facts do not go in code.** A measurement, a scan result, a "we tried X and reverted it"
  — these belong in `docs/adr/`, which is dated by construction and can mark a record **superseded**. A comment
  can do neither, so a stale measurement in one reads as current fact forever. **Every wrong claim found in the
  2026-08-23 audit was a dated measurement living in a comment** — a four-vCPU runner that had two cores, a
  suite with "no machine-global state left" that had some, a diff tool reported as finding "0 files changed"
  that in fact selected zero. Length is what made them credible: **prose reads as rigour whether or not rigour
  is present.**
- **[gated] How long something took is not written down — not in a comment, not in the docs.** A run's
  duration (a job, a suite, a step, a test, a tool, a request) describes one machine under one load on one
  day; nothing re-measures it, and it keeps its authority after it has stopped being true. Write the decision
  it supported instead — "packaging is cheap next to the suite", "the longest job, at twice the rate" — and
  size a timeout by what the work scales with, generously. **What stays** is a *configured or specified*
  duration, which is a fact about the code: a `timeout-minutes` value, a 30-second bind timeout, `~100ms`
  batching, a `< 5ms` jitter target. Counts, sizes and shares of spend are not execution times and keep their
  dates as before; a ratio between two runs ("about a third faster") is reasoning, not a recorded time.
  **The decision records in `docs/adr/` are exempt**: dated by construction and never edited, a figure there
  shows its age. `check-execution-times.mjs`, in `docs:check`, fails on the unambiguous shapes of a recorded
  run — `measured mean`, a minutes-and-seconds figure, a duration straight after *took*/*ran*/*measured*/
  *averaging*, an approximate `~Ns` — in every Markdown file outside the ADRs and every code comment. Anything
  subtler is review's, and a configured duration that happens to match is reworded rather than exempted.
- **[convention] Standards belong in the supporting docs, not in prose comments.** How an external requirement
  is met goes in `../reference/spec-conformance.md` and in the `///` on the member that implements it, with its
  citation — *"HL7 v2.5.1 ends at MSH-21 (§2.15.9)"* earns its place on the member it governs.
- **[convention] Do not narrate the sequence of changes.** "First X, then Y, then reverted, now Z" is
  archaeology. The commit that made each move already explains it, and an ADR holds the ones worth keeping.
  **[gated]** for its two clearest markers: a code comment may not say "used to" (except after *be* or *get*,
  where it means *use*) or "previously" (except hyphenated, where it describes state). `docs:check` runs
  `check-comment-narration.mjs` over every code tree, joining wrapped lines so a phrase cannot straddle a break;
  a phrase in quotes or a code span is a mention and passes. Rewrite a hit as the hazard it guards against in the
  present tense — "awaiting it hangs the caller", not "this used to hang the caller".
- **[convention] State the boundary, never the count.** A sentence saying how many areas, steps, references or
  required checks there are is wrong the first time the number changes, and nothing fails when it is. Say what
  is in and what is out, and let a listing or a gate produce the number when someone needs it.
- **[gated] Do not cite this repository's issues or pull requests by number** — not in a comment, a string, or
  the docs. The project moves to a new public repository without this one's history, so a cited number ends up
  naming nothing, or once the new numbering reaches it, something unrelated that reads as correct. State the
  fact the number stood for: what was observed, and when. `check-issue-refs.mjs`, in `docs:check`, fails on a
  labelled citation (`PR`, `pull request` or `issue` before `#` and digits, or a link into this repository's
  issues or pulls) in any tracked text file, and on a bare `#` with two or more digits in Markdown and code
  comments — not after a word character, `&`, `;`, `/`, `#` or `.`, and not six or eight digits long, so an HTML
  entity, an upstream `owner/repo` reference and a colour all pass. Single digits pass on purpose: "message #3"
  is ordinary content here. An upstream project's issue is fine, written as `owner/repo` and the number.
- **[convention] A comment longer than the code it explains is a smell** — a multi-paragraph preamble over a
  six-line function is the clearest form. Move the depth to `docs/reference/design.md`, which costs a reader
  nothing until they open it, and leave a pointer. `CLAUDE.md` is the opposite case: it loads in full every
  session, so it is the one file where length carries a standing price — and the one place that price is
  **[gated]**. It is held under **Codex's own 32 KiB default** for project instructions rather than under the
  number in `.codex/config.toml`: `check-ai-config.mjs` fails both when the file exceeds the limit and when the
  limit exceeds that default, so raising the limit is not a way out. Room comes from moving a section into a
  nested `CLAUDE.md` named in the root's directory-guidance table, which is gated in both directions too. The
  ceiling is deliberately the default rather than a chosen budget, because a session that never picks up the
  config still reads the whole file — a larger limit only works for one that did.
- **Everything above except that ceiling is ungated, and cannot be.** No check tells a comment that closes a
  door from one reciting a changelog, and a line-count rule would delete the measurements first, because those
  are the long ones. A file's total size is checkable; whether its prose earns its length is not. That is a
  reading, which is why it lives here and is applied at review.

## Analyzers & the no-suppression rule

- **[gated]** `AnalysisLevel=latest-Recommended`: the .NET quality rules (CAxxxx), IDE style rules
  (`IDE0005/0040/0044/0051/0052/0161`), `Microsoft.VisualStudio.Threading.Analyzers` (VSTHRD), and
  `Microsoft.CodeAnalysis.BannedApiAnalyzers` (RS0030 — banned symbols in `BannedSymbols.txt`, e.g.
  `DateTime.Now`/`Today`; the app standardizes on `DateTimeOffset.UtcNow`) all surface as warnings → build errors.
  The analyzer packages are `GlobalPackageReference`s. A handful of rules that fight intentional patterns are
  dialed down in `.editorconfig` (`none`/`suggestion`) **with an inline reason**; test projects relax `VSTHRD200`
  (no `Async` suffix).
- **[convention] A rule is enabled only if we expect every hit to be acted on.** The bar is not "is it
  occasionally right" but "will a developer fix this". Findings nobody triages train the reader to scroll past
  the build log, taking the rules that *do* matter down with them — the same reasoning that keeps an advisory
  check out of the gating set until it can hold at zero.
  This is why **`AnalysisMode=All` is deliberately not enabled.** It switches on the rest of the CA catalogue,
  much of it opinionated (globalization, performance micro-rules), and would add a large body of suggestions
  with no expectation that they get actioned. `latest-Recommended` is the chosen set precisely because a
  violation of it is worth stopping the build for. Enabling a *specific* further rule is fine when there is a
  reason to want it; enabling the catalogue wholesale is not.
- **[gated] In-source suppressions are blocked, not just discouraged** — in every language; see **Bypasses**
  below for the full policy and the sanctioned alternatives. `[SuppressMessage]` is banned via
  `BannedSymbols.txt` (RS0030, build error) and `#pragma warning disable` fails the CI "No analyzer suppressions"
  grep. **Fix the root cause, or dial a rule's severity in `.editorconfig` with a reason — never suppress
  inline.** If a diagnostic can only be silenced by a suppression, treat it as a signal the approach is wrong:
  e.g. an `ITransportChannel` test double stays a hand-written fake because NSubstitute can't arrange its
  `ValueTask<int>` member without tripping CA2012/VSTHRD110.
- **[convention] The NuGet audit warns loudly but does not break the build.** `NU1901`–`NU1904`
  (vulnerable-package audit) are listed in `WarningsNotAsErrors` in `Directory.Build.props`, so
  `TreatWarningsAsErrors` does **not** promote them. This is deliberate and was changed on purpose: the audit
  fires at *restore*, so as an error it makes the whole codebase uncompilable — including while you are part way
  through fixing the very advisory it is reporting, which is when you most need a working build. A warning still
  appears in every local build and in CI. **Treat one as work to do now**, not as noise: fix by bumping or
  pinning, never by suppressing. Transitive deps are patched via `CentralPackageTransitivePinningEnabled` + a
  `PackageVersion` (e.g. `Microsoft.OpenApi` pinned to a patched 2.x over what `Microsoft.AspNetCore.OpenApi`
  pulls in).

### Every rule that can fail your build

The prose above explains the rules worth arguing about. This is the complete list, so there is one place to look
when the build rejects something and the message alone isn't enough. **`npm run docs:check` fails if a rule set to
`warning`/`error` in `.editorconfig` is missing here**, or if anything here names a rule nothing configures — the
guard exists because layout stayed documented as a convention for a while after `IDE0055` began failing builds.

Grouped as `.editorconfig` groups them; descriptions are that file's own.

| Rule | | Rule | |
|---|---|---|---|
| **Types over inference** | | **Whitespace, braces and layout** | |
| `IDE0008` | use explicit type instead of `var` | `IDE0011` | always use braces, even on one-liners |
| | | `IDE0055` | formatting: braces, indentation, blank lines, using order |
| **Usings and namespaces** | | **Accessibility and immutability** | |
| `IDE0005` | remove unnecessary usings | `IDE0003` | do not qualify with `this.` |
| `IDE0065` | `using` directives outside the namespace | `IDE0032` | use auto property |
| `IDE0130` | namespace must match folder structure | `IDE0040` | require accessibility modifiers |
| `IDE0161` | file-scoped namespace declaration | `IDE0044` | make field readonly |
| | | `IDE0251` | member can be made `readonly` |
| **Expression-bodied members** | | **Dead code** | |
| `IDE0021` | constructors | `IDE0051` | remove unused private member |
| `IDE0022` | methods | `IDE0052` | remove unread private member |
| `IDE0023` | conversion operators | `IDE0059` | remove dead store |
| `IDE0024` | operators | `IDE0060` | remove unused parameter |
| `IDE0025` | properties | `IDE0200` | remove unnecessary lambda (use a method group) |
| `IDE0026` | indexers | | |
| `IDE0027` | accessors | **Object creation and collections** | |
| `IDE0053` | lambdas | `IDE0017` | use object initializer |
| `IDE0061` | local functions | `IDE0028` | use collection initializer |
| | | `IDE0090` | `new()` when the target type is apparent |
| **Pattern matching and null handling** | | `IDE0300` | collection expression for array |
| `IDE0016` | use throw expression | `IDE0301` | collection expression for empty |
| `IDE0019` | pattern match over `as` + null check | `IDE0303` | collection expression for `Create` |
| `IDE0020` | pattern match over `is` + cast | `IDE0304` | collection expression for builder |
| `IDE0031` | use null propagation | `IDE0305` | collection expression for fluent (`.ToList()` → `[.. x]`) |
| `IDE0066` | use switch expression | | |
| `IDE0078` | use pattern matching | **Small simplifications** | |
| `IDE0083` | use `not` pattern | `IDE0001` | simplify name |
| `IDE0270` | use coalesce expression for a null check | `IDE0002` | simplify member access |
| | | **Test analyzers** (`tests/` only) | |
| | | `xUnit1042` | `[MemberData]` source returns `TheoryData<>`, not `object[]` |
| **Found by the analyzer audit** | | | |
| `IDE0048` | add parentheses for clarity | `IDE0330` | use `System.Threading.Lock` over `object` |
| `IDE0062` | make local function `static` | `IDE0370` | suppression is unnecessary (redundant `!`) |
| `IDE0120` | simplify LINQ expression | `SYSLIB1045` | `[GeneratedRegex]` over `new Regex(…)` |
| `ASP0027` | no hand-written `public partial class Program` | `VSTHRD111` | `ConfigureAwait` — **libraries only**, see below |
| | | `IDE0004` | remove unnecessary cast |
| | | `IDE0018` | inline variable declaration |
| | | `IDE0034` | simplify `default` expression |
| | | `IDE0063` | use simple `using` statement |
| | | `IDE0074` | use compound assignment |
| | | `IDE0075` | simplify conditional expression |
| | | `IDE0180` | use tuple to swap values |

Enforced but not `dotnet_diagnostic` entries, so the guard allows them by name: `CS1591` (compiler, via `NoWarn`),
`CS9113` (compiler), `IDE1006` (the `dotnet_naming_rule.*` block), `RS0030` (BannedApiAnalyzers), and
`CA1826`/`CA1829`/`CA2012` (on by `AnalysisLevel`, not set explicitly).

`NU1901`–`NU1904` are **not** in this list: they are real warnings that stay warnings (see the NuGet-audit rule
above), so they cannot fail a build and do not belong in a table of rules that can.

Deliberately **off**, with the reason recorded in `.editorconfig` so they are not re-proposed: `IDE0045`/`IDE0046`
(they rewrite `if`/`else` into ternaries, inverting the guard-clause convention), `IDE0058` (flags 270 idiomatic
discarded return values) and `IDE0290` (primary constructors).

## Tests

- **[convention] Backend:** xUnit with its **built-in `Assert`** — no third-party *assertion* library. For test
  doubles, use **NSubstitute** (MIT) — **including for stateful/behavioral collaborators**, which it handles via
  `Arg.Do`/`When().Do()` capture, `.Returns(ci => …)` callbacks, and a small substitute-factory helper to DRY the
  arrange. Hand-write a fake **only where NSubstitute genuinely cannot express the double**, and document why at
  the fake; awkwardness is not a sufficient reason. The sole standing exception is a `ValueTask`-returning member
  (see the suppression note above). One test project per library under `tests/`. Use `Assert.Single`/`Assert.Empty` for count-1/count-0 (xUnit2013) and the `.Count`
  property over `.Count()` (CA1826/CA1829); mind the `Assert.Equal(expected, actual)` argument order. Transport/
  codec tests bind a real loopback socket by configuring `Port = 0` and awaiting
  `ITransportEndpoint.ListeningPort`. **Never pre-allocate a port**: any "find a free port" helper has to release
  it before you can bind it, so it is racy by construction, and a guard test fails the build if the pattern
  reappears. **There is no exception.** The guard's exception list holds one entry: the file that has to contain
  the pattern in order to search for it.
- **[gated] One type per test file, and a test class exposes only its tests.** Two rules with one purpose: a
  helper that hides in a file named after somebody else's tests is unfindable, so the next person writes their
  own. That is not hypothetical — the racy free-port helper ended up duplicated across **five** files under three
  names, and two unrelated fake channels were both called `FakeChannel` (now `ScriptedChannel` and
  `InertChannel`, in files of their own). A test class may expose its constructor, its `[Fact]`/`[Theory]`
  methods, `Dispose`, and a `MemberData` source — xUnit requires those to be public, and the gate detects them
  from the `nameof` in the attribute rather than from a list. Anything else public means a helper class is
  wanted. Gated by `Architecture.Tests/SingleTypePerTestFileTests` and `TestClassSurfaceTests`.
- **[convention] `InternalsVisibleTo` is for a branch no public entry point can reach, and nothing else.** The
  case it exists for is `EmbeddedJsonLines`: the JSON Lines resources it parses are generated and committed, so a
  missing resource, a blank line and a line deserializing to nothing cannot be produced through the public API, and
  what the resource layer does with a file that is not well-formed would otherwise be whatever the code happens
  to say. Declare it on the one project that needs it — `<InternalsVisibleTo Include="…Tests" />` in that
  `.csproj`, never in `Directory.Build.props`, which grants it to every project at once — and name a single test
  assembly. It is **not** a way to reach a class whose public surface is awkward to set up: that is a design
  problem, and widening visibility hides it rather than fixing it. An internal member reached this way files
  with the non-public members (see Member layout) and carries a doc saying why it is internal — silence there
  reads as an ordinary helper somebody may then call from production code.
- **[gated] `ConfigureAwait(false)` is required in the libraries and not asked for in the applications.**
  `VSTHRD111` is `none` by default and `error` for the six library projects under `src/`, scoped with
  `[src/SynapticLens.<Project>/**]` sections. The libraries can be awaited by a caller whose context we do not
  control, which is the only situation where the missing `ConfigureAwait` deadlocks; `SynapticLens.Api` (ASP.NET
  Core has had no sync context since 1.0) and `SynapticLens.Hl7.Worker` (a console process) genuinely do not
  need it, and neither do tests. **Mind the glob**: `[src/X/**]`, *not* `[src/X/**/*.cs]` — EditorConfig's `**/`
  requires at least one intervening directory, so the `*.cs` form silently skips every file at a project's root
  and yields a section that enforces almost nothing while looking green.
- **[convention] A default arm that is real behaviour beats an exhaustive switch.** `IDE0010`/`IDE0072`
  ("populate switch") are **off**: across the seven sites in this repo the default arm is usually the correct
  handling of every unnamed member — a new `IheAssertionKind` leaf *should* route to `Test()`, and an
  unrecognised `MdcTermStatus` *should* produce no finding. Enumerating those adds arms that all do the same
  thing and tempts the next reader to delete the "redundant" default. The two switches that did want
  exhaustiveness both key off `Protocol`, and they get an executable guard instead
  (`TransportFactoryTests`, `Hl7CodecSelectionTests`), which fails if a protocol is added without its own
  transport or codec — and says why, which a `case` label cannot.
- **[gated] Analyzer rules are escalated one id at a time, never by category.** xunit.analyzers ships its rules
  at **info** severity, and `TreatWarningsAsErrors` only promotes *warnings* — so that whole family is invisible
  to CI and shows only in an IDE. `xUnit1042` (a `[MemberData]` source must return `TheoryData<>` rather than
  `object[]`, so a source and a test signature that disagree fail at compile time instead of mid-run) is the
  first one escalated, in the `[tests/**/*.cs]` section. **Per-id, not `dotnet_analyzer_diagnostic.category-*`**,
  because a category-wide setting lets a future analyzer release add rules that break the build with no code
  change — the same failure mode the NuGet audit was just moved off. Measured before escalating: with every
  xUnit id forced to warning across the solution, `xUnit1042` was the *only* rule that fired anywhere.
  **Finding the undecided ids takes a sweep with two settings, not one**: `dotnet_analyzer_diagnostic.severity =
  warning` *and* `TreatWarningsAsErrors=false`. With warnings still fatal the build stops at the first project
  that fails and never analyses its dependants, so the sweep under-reports and looks smaller than it is. Each id
  it turns up is escalated, fixed, or set to `none` in `.editorconfig` with its reason. An analyzer package bump
  can add a rule at info severity, which the build never shows, so a bump is the time to sweep again.
- **[gated] No test shares state with another test.** Two things outlive a test and both are banned by
  `TestsDoNotShareStateTests`: a **class/collection fixture** (`IClassFixture`, `ICollectionFixture`,
  `[Collection]`, `CollectionDefinition`) and a **mutable static field**. `static readonly` and `const` are fine
  — the suites hold expected values and compiled regexes that way, and they carry nothing between tests. If an
  expensive setup ever genuinely earns a fixture, add it to the exception list *with its reason*; the list is
  empty today. **An ordinary `private readonly` field is not shared** — xUnit builds a new instance of the test
  class per test, so holding the SUT or a collaborator in one is fine and is deliberately *not* flagged. Building
  the SUT inside each test is a matter of taste here, not isolation, and is not enforced: no check can tell the
  subject of a test from a collaborator.
- **[convention] A test project's own helpers live in its `Common/` folder.** Anything in a test project that is
  not a test class — fixtures, builders, source-tree readers, the conformance suite's requirement catalogue —
  goes in `Common/`, so a project's root lists only things that assert. Named `Common/` rather than
  `TestSupport/` so it cannot be read as the shared `SynapticLens.TestSupport` *project*; these are its opposite,
  deliberately project-local. `IDE0130` is gated, so the namespace gains `.Common` and consumers take a `using` —
  the namespace then states where the type lives, which is the point. (This move is also what exposed a test
  helper class named `Net`: it only ever resolved because it shared a namespace with its callers, and became
  ambiguous with `System.Net` the moment it moved. It is now `NetFixtures`.)
- **[gated] Shared test helpers live in `SynapticLens.TestSupport`, and it holds no tests.** That project is the
  home for helpers several test classes need — a transport double, the repository-root walk-up, and whatever
  else earns its place. A helper there takes arguments and returns values; **an assertion belongs to the suite
  that makes it**, because the project references no test framework at all — no xunit, no
  `Microsoft.NET.Test.Sdk`, no runner. Three rules keep it honest, each naming its exceptions: **one in-memory
  `ITransportChannel`** (`OneInMemoryChannelTests`), **one repository-root finder**
  (`OneRepositoryRootFinderTests`), and **no tests and no test framework in the support project**
  (`TestSupportHoldsNoTestsTests`, which reads both the source and the csproj). That last one matters because a
  `[Fact]` there used to compile and never run — measured: a planted one executed zero times while the suite
  total stayed put — and because the framework reference that made it compile also made an IDE test explorer
  host the library and fail on a manifest naming packages a library never copies out.
  **The conformance suite is excluded on purpose** and keeps its own `WireChannel` and `RepoLayout`; see
  `SuiteRulesTests.TheSuiteDoesNotBorrowFixturesFromTheUnitSuites` for why, and note it would have passed that
  rule only because the rule matches the literal string `.Tests`. Do not consolidate it in.
- **[gated] A test does not touch the disk.** Real I/O is slower, needs a writable `%TEMP%`, and leaves files
  behind when a run is killed. Production code takes a seam sized to what it actually needs: `MessageLibrary`
  takes an `IFileSystem` (it reports each file's length and timestamp, so the seam has to carry metadata),
  `FileSink` takes a `Stream` (it never needed a file system — only `Write`/`Flush`/`Dispose`). Use
  `MockFileSystem` and `MemoryStream` in the tests. **Named exceptions only**, all of them checks that read the
  repository's own source — `SourceTree`, `DeclaredTypes`, `RepoLayout`, `TestClassSurfaceTests`,
  `SuiteRulesTests`, `TraceabilityTests`, `ListeningPortTests`, and the gate itself: a rule about which files
  exist and what they are named cannot be verified against an imaginary file system. Gated by
  `Architecture.Tests/TestsDoNotTouchTheDiskTests`.
- **[gated] A test does not open a socket unless the network is what it is about.** The same rule one layer
  over, and cheaper to adopt: the seam already existed. `ITransportEndpoint`/`ITransportChannel` is what an
  `INetwork` would have been, so there was nothing to introduce —
  `TestSupport/InMemoryTransport` is simply an in-memory implementation of it, paired with
  `TestSupport/DuplexChannel` (duplex, unlike the one-sided `ScriptedChannel`, because a receiver must read a
  message *and* write an acknowledgement back).
  The gain is **determinism, not speed**: no firewall prompt, no dependence on a CI sandbox permitting binds, no
  multi-second connect backoff when a test wants a connection to *fail*.
  **The boundary is the whole rule.** Network semantics are where a double becomes fiction — partial-read
  reassembly, MLLP framing across a segment boundary, datagram boundaries, connection reset, the bind/port
  contract, and TLS/mTLS handshakes, which an in-memory pipe cannot perform at all. Those keep real sockets;
  everything that merely *reaches through* a connection to get at a lifecycle, a status transition or an ACK
  decision does not. `ReceiverTests` was split along exactly that line, leaving `ReceiverBindingTests` on
  sockets, so the exemption is one file rather than the whole suite.
  **Eight named exceptions**, each with its reason in the gate: the transports' own tests, the port contract,
  framing over a real stream, the receiver's binding half, a Server-role stream accepting a real peer, the Api
  integration test that drives the real DI graph, the factory test that constructs endpoints but never binds,
  and the gate itself. Gated by `Architecture.Tests/TestsDoNotOpenSocketsTests`. Note the pattern matches source
  text including comments — phrase prose so it does not spell out a construction.
- **[convention] Never assert an upper bound on elapsed wall-clock time.** A test may assert that something did
  not happen *too early* — that is the code's contract — but not that it happened soon enough, because how long
  a scheduled wait actually takes belongs to the machine. Measured here on a box with twice as many busy threads
  as cores, a nominal 100ms gap came back ten times late; the assertion `InRange(gap, 80, 160)` failed **17 of 30
  runs** under that load and none at all when the box was idle, which is exactly the shape of a test that reports
  its environment. Likewise **do not sleep to reach a point mid-run** — act from a callback the run itself
  invokes, so the moment is reached by construction rather than by the machine cooperating.
- **[gated] Name test methods in PascalCase, no underscores** (`BuildsMsaWithExpectedCode`, not
  `Builds_msa_with_expected_code`) — `CA1707`, the same rule as production code. **[convention]** Case acronyms
  like the constants do (`Msh`, `Tls`, `Http`), not all-caps.
- **[gated] Frontend:** Vitest + React Testing Library under `app/src/__tests__/` (`*.test.tsx`); `npm test` runs
  in CI.
- **[convention] Assert on stable identifiers** — validation rule ids, ACK codes, and timing-warning codes are
  `const`s (see [spec-conformance](../reference/spec-conformance.md) §9); assert on them so a behavioral change
  fails a named, traceable test.
- **[convention] Don't write tautological tests** — a test's expected value (and any hardcoded input wire value)
  must be an *independent oracle*: write the literal (`"AA"`, `"MSH"`, …), not the same `const` the production
  code uses. Referencing `Hl7AckCodes.Accept` on both sides means the test restates production and can't catch a
  wrong constant *value*. (Assert *against* a constant's identity only when the constant itself is the contract —
  e.g. a rule/warning id whose exact string is externally specified.) **[gated]** for the HL7 vocabulary:
  `AssertionsUseLiteralOraclesTests.cs` fails an xUnit assertion whose expected argument is a member of
  `Hl7Segments`, `Hl7AckCodes` or `Hl7MessageTypes`.
- **[convention] Touching an uncovered area means adding tests as part of the change** — that's how the area stops
  being untested.
- **[gated] Standards/requirements-compliance changes must be enforced by a conformance test** (in
  `tests/SynapticLens.Conformance.Tests`), never asserted by a comment. That suite holds itself to stricter rules
  than the unit suites — see below.

### The conformance suite

The conformance suite is the evidence behind a compliance claim, so it is held to a stricter standard than the
unit suites. **Those standards are self-enforcing**: each is a self-test in
`tests/SynapticLens.Conformance.Tests/SuiteRulesTests.cs` (plus `TraceabilityTests.cs`), and each has failed
loudly at least once — this list is the human-readable index of a machine-enforced discipline, not a wish. When
you add a conformance test:

- **[gated] Declare the requirement it enforces** with `[Requirement(id)]`, where the id is a `const` in
  `ConformanceRequirements`. An undeclared test is untraceable evidence — it can't appear in the generated matrix,
  so nobody can tell what it proves. Conversely, **every catalogued requirement needs ≥1 enforcing test**
  (`TraceabilityTests`): a claim with no test that would fail without it is not a claim.
- **[gated] Exercise the real implementation — no mocking framework.** A mocked subject proves only that the mock
  was configured as expected, which is not evidence of conformance. (The rule reads the `.csproj` text, not the
  loaded assemblies, so a merely-*present* mocking package fails before anyone writes the first mock.)
- **[gated] Carry your own fixtures — no `ProjectReference` to a `*.Tests` unit suite.** The suite must stand
  alone, or a change made for some unrelated unit test can silently move the evidence.
- **[gated] Write each requirement as a plain-English guarantee** — a full sentence (capitalised, ends in a full
  stop, ≥ 40 chars) that states the *observable behavior*, naming no method (`()`/`_` are rejected). The matrix is
  read by people who don't read C#.
- **[gated] Cite a known authority for each requirement, or mark it internal.** Every requirement's
  `RequirementSource` names an external standard from a fixed set (`IHE ITI TF-2x`, `HL7 v2.5`, `HL7 MLLP R1`) with
  a citation — and, for a publicly-readable standard like IHE Appendix C, the URL a stakeholder can open — **or**
  declares itself `SynapticLens design`. This keeps a design decision from masquerading as standards conformance,
  and stops an invented reference (a wrong version, a fictional appendix) slipping in. Behavior that is *our* choice
  rather than an external mandate — ACK case-leniency, generated-id shape, `Detail` wording — belongs in a unit
  suite, not here.
- **[gated] Keep ids and sections well-formed** — id `AREA-WhatItGuarantees`, section a spec clause like `§4.1`.

The suite also inherits the general rules above — the **literal-oracle / no-tautological-test** rule especially:
its expectations are literals, not the production `const`s. And the generated
[`conformance-traceability.md`](../reference/conformance-traceability.md) matrix is drift-gated, so it cannot fall
out of step with the catalogue.

## Frontend

- **[gated] Application code is linted with type information; tests are not.** `eslint.config.js` puts
  `src/**` (excluding `__tests__`) on `typescript-eslint`'s **`recommendedTypeChecked`** tier via
  `parserOptions.projectService`. That is what enables `no-floating-promises` and `no-misused-promises` — the
  frontend counterpart to the VSTHRD async analyzers on the backend, and rules that need type information, so
  the untyped `recommended` tier simply does not have them.
  **Tests stay on the untyped tier deliberately.** Measured when this landed: the type-checked tier reported
  **103** findings in tests against **55** in application code, and all **77** `no-unsafe-*` among them came from
  untyped `.mjs` imports and loose mocks — application code had **zero**. Same call as scoping `VSTHRD111` to the
  libraries: apply a rule where its failure mode is real, and do not pay for strictness over test doubles.
  Cost is real but small: `npm run lint` is somewhat slower.
  One wrinkle worth knowing: `projectService` rejects any path it cannot find on disk, which broke
  `eslintI18nRule.test.ts` — it lints a *virtual* probe file (a name with no file behind it) through the real
  config on purpose. Hence the `allowDefaultProject` entries naming the probes (a `.tsx` one and a `.ts` one);
  without them the test passed while checking nothing, because the parse error it produced was filtered out as
  "not an i18n finding".
- **[gated] The Simulator and the Receiver do not import each other.** They are two directions of one
  capability and share through `app/src/shared/`; a direct import between them is what the parity rule exists to
  prevent. Enforced with ESLint's built-in `no-restricted-imports` (no extra dependency), the frontend
  counterpart to `Architecture.Tests/LayeringTests`.
- **[gated] Colours come from semantic tokens.** `no-restricted-syntax` rejects raw Tailwind palette classes
  (`bg-slate-500`, `text-red-400`, …) in both string and template literals, because a class list is often built
  from both. Tokens are theme-aware; a palette class looks right in whichever theme it was written in and wrong
  in the other. **Exceptions are whole files, not inline escapes**, so the sanctioned set stays countable:
  `shared/ui/Button.tsx` and `workspace/workspaceTypes.ts`. Adding an escape hatch means adding a file to that
  list, which is a visible decision. The rule immediately found real drift — the unknown-workspace-type chip
  was sitting in `TabBar.tsx`, outside the exception; it now lives with the other identity colours.
- **[gated] A background is a token, never an alpha blend.** The same `no-restricted-syntax` block refuses a
  `bg-` class with an opacity modifier (`bg-accent/10`, `has-[:checked]:bg-accent/15`), because
  `themeContrast.test.ts` reads `--name: #hex` declarations and a blend is a background it never measures. A
  selected surface is `bg-surface-selected`. `bg-black/50`, the modal scrim, is exempt in the selector itself:
  the text over it sits on the dialog's own opaque surface. It lives in the palette rule's block because a second
  block setting `no-restricted-syntax` would replace those selectors rather than add to them;
  `eslintColourRule.test.ts` drives both through the real config.
- **[convention] Raw form controls are *not* gated, and that was measured.** The obvious proxy for "keep the
  control vocabulary small" — no `<button>`/`<input>` outside the `shared/ui` primitives — was specified, measured, and
  rejected: **19 of the 20** occurrences are bare `<button>`s that are semantically correct (a tab-close glyph,
  a disclosure toggle, clickable list rows) and want none of the primitive's chrome, and the one `<input>` is an
  inline rename editor. Forcing them through `Button` would need a "ghost" variant existing only to opt out.
  The convention stands; the rule would have made the code worse, so it is a review concern.
- **[convention] A rejected promise gets a home.** Components surface failures through local `error` state
  rendered as `text-err`; `shared/toMessage.ts` turns a thrown value into something readable: the sentence a
  response carries — a string body, or an RFC 9457 problem body's `detail` — then the caller's translated
  fallback, and the error's own message only when no response arrived. A body is never rendered as JSON, a
  problem's English `title` is never shown, and an empty body (axios hands over `""`, not nothing) takes the
  fallback; `toMessage.test.ts` pins each case. A failure with no component of its own goes to one of three
  shell-level homes: the **status banner** (the backend process and the live connection), a **notice**
  (`shared/appNotices.ts` — a shell action that failed, or something of the user's that was not kept), or an
  **error boundary** (a render that threw). Below that — i18n init, a rollback behind an error already shown, a
  subscription the connection state covers — `shared/reportError.ts` is the single sink, on the console. One
  function rather than scattered `console.error` calls, so there is one place to change. **`void` means
  "deliberately ignored"** and is only correct where the callee already handles its own failure.
  `docs/reference/design.md` (*Failure paths*) has which failure goes where, and why not every `reportError` is a
  notice.
- **[gated] An IPC handler checks who is asking.** `no-restricted-syntax` in `app/eslint.config.js` refuses
  `ipcMain.handle`/`on`/`handleOnce`/`once` anywhere under `app/electron/`, so every handler registers through
  `ipc` (`guardIpc`, `electron/windowSecurity.cjs`), which runs it only for the window's top frame on the app's own
  page. A handler on `ipcMain` directly answers any frame and works perfectly, which is why it is refused rather
  than reviewed; `eslintIpcRule.test.ts` drives it through the real config. Wrapping every handler once, rather
  than checking in each, is what covers a handler added later before anyone writes it.
- **[gated] A catch says what it does about the failure.** `no-restricted-syntax` (`SILENT_CATCH` in
  `app/eslint.config.js`) refuses an empty catch block and an empty `.catch(() => {})` handler, in `src/` and in
  the Electron main process, comments or not — ESLint's own `no-empty` counts a comment as content, and
  `catch { /* ignore */ }` turns a failed action into a click that seems to do nothing. Any body passes:
  show it, report it, return a default. The selectors share the palette rules' list for the same reason those do,
  and later blocks give the two palette-exempt files the catch selectors without the palette ones (plus the
  returned-prose ones for the `.ts` file); `eslintSilentCatchRule.test.ts` drives every case through the real
  config.
- **[gated] TypeScript, migration complete.** `tsconfig` is `strict`, and `src/` is 100% `.ts`/`.tsx`: lint
  refuses a JavaScript file there (`eslintTypeScriptOnlyRule.test.ts`), because `allowJs` is on so the tests can
  import the Electron `.cjs` modules with their JSDoc's types. `npm run typecheck` is gated in CI. The
  `api/` layer is typed from the OpenAPI contract (`schema.d.ts`, via `openapi-typescript`), so a C# DTO change
  surfaces as a frontend compile error. Note: import specifiers keep the **`.js` extension even for `.ts` files**
  (e.g. `import … from './foo.js'` resolving to `foo.ts`) — Vite/Vitest/tsc bundler resolution maps `.js`→`.ts`,
  so don't rewrite the extensions when converting a file's consumers. The Electron main-process modules stay
  CommonJS (`.cjs`, outside `src`), typed by JSDoc that `tsconfig.electron.json` checks under `strict` as part of
  `npm run typecheck`; no hand-written declaration sits beside one.
- **[gated] ESLint + Prettier** (`npm run lint` / `format:check` in CI). Prettier owns formatting (single quotes,
  no semicolons; `eslint-config-prettier` disables conflicting rules). A `.tsx` file should export **only
  components** — put context objects, hooks (`useX`), and constants in a sibling camelCase `.ts` module (e.g.
  `workspaceContext.ts` + `WorkspaceProvider.tsx`), so `react-refresh`/Fast Refresh stays happy.
- **[convention] Use semantic Tailwind tokens** (`bg-surface`, `text-content`, …) — no hardcoded `slate-*`/`sky-*`
  colors, so light/dark both work. Tailwind classes must be **literal** (the scanner reads source text —
  `sm:grid-cols-${n}` never generates); use a lookup map of whole class names.
- **[convention] Reuse the `app/src/shared/ui` primitives** (`Button`, `Input`, `Field`/`Checkbox`, `Panel`,
  `CollapsiblePanel`, `SegmentedControl`) and keep the control vocabulary small — extend a primitive rather than
  add one-off controls. `SegmentedControl` is what that rule looks like when it bites: the theme picker and the
  field-path notation picker were the same `role="radio"` button row and the same class strings, written twice in
  one 637-line file, and CLAUDE.md listed "the segmented control" as a sanctioned *single* one-off. Splitting the
  file put them ten lines apart and the duplication was obvious. **A one-off is worth re-checking the moment a
  second one appears** — that is the point at which it stops being an exception and starts being a primitive.
- **[convention] Settings panels are one module each.** `SettingsDialog.tsx` is the `NODES` registry plus the
  dialog chrome and nothing else; each tab's panel is its own file, shared layout is in `SettingsSection.tsx`,
  the dotted settings paths are in `settingsPaths.ts` (a `.ts` module, since a `.tsx` should export only
  components), and the feed panels are shared from `FeedPanels.tsx` parameterised by path + column registry so
  the Simulator and Receiver tabs cannot drift. Adding a tab is an import and a registry entry.
- **[convention] Simulator ⇄ Receiver parity** — anything not direction-specific lives in a shared building block
  and changes both sides at once; justify anything that lives in only one domain.
- **[gated] User-facing text goes through i18n** (`react-i18next`). Use `const { t } = useTranslation('<ns>')` with
  strings in `app/src/i18n/locales/en/<ns>.json`, keys reading `area.section.item`. **Prose only** —
  technical/canonical formatting (protocol casing like `TCP`/`UDP`) stays in code and is never translated. Watch
  the `t` name inside a `.map((t) => …)` callback (rename the item so it doesn't shadow). **`npm run i18n:check`
  is gated in CI, and runs in both directions** — every `t('…')` key must resolve against the en catalog, *and*
  every catalog key must be reached by something, so a key nothing renders fails the build rather than sitting
  there. Keep keys literal-first; a dynamic key (`t(\`types.${x}.name\`)`) must declare its expansions with an
  adjacent `// i18n-keys: a b c` comment, and **the annotation must match the shape of the key it declares** —
  one anywhere in the file used to vouch for every dynamic key in it. A key reached through an indirection the
  scan cannot follow (a ternary inside `t()`, a key carried as data) counts as reached if it appears as a bare
  string literal; the smoke suite's `label(ns, key)` counts too, and its annotations name the namespace because
  those files bind none.
- **[gated] A `.ts` module hands back keys, never English.** JSX text is held by `i18next/no-literal-string` and
  `i18n:check` reads the keys in `t()` calls, so prose a plain module composes — `return 'just now'`,
  `` `${n} min ago` `` — reaches every language unchanged with both green, and the pseudo-locale cannot show it
  either, since it only alters what passes through the catalogue. Return a key and its params instead
  (`shared/listenDescription.ts`, `RecentItem.detail`) and translate where it renders; a key carried as data
  belongs in an `i18n-keys:` annotation too, which is what makes `i18n:check` hold it to the catalogue rather than
  only count it as reached. `RETURNED_PROSE` in `app/eslint.config.js` refuses prose returned from any `.ts`
  module under `src/` — letters separated by whitespace, or a word set off from an interpolation — while leaving
  keys, ids, class tokens and a message passed straight to a call (`reportError`, `new Error`) alone. The plugin's
  own `mode: 'all'` is the obvious tool and is unusable here: it reports every id, key and DOM selector in these
  modules. `eslintReturnedProseRule.test.ts` drives it through the real config.
- **[convention] Settings** go through the versioned settings object; new machine-dependent defaults resolve in
  the Electron main process.
- **[gated] Accessibility** (`eslint-plugin-jsx-a11y`, inside `npm run lint`). It ran **advisory for exactly one
  change** while its 8 findings were worked off, then moved here — which is the path an advisory check should
  take once it can hold at zero, rather than reporting indefinitely. The findings were not pedantic: the
  workspace tab strip had `onClick` on a `<div role="tab">` with no `tabIndex` and no key handler, so **it could
  not be operated from the keyboard at all**, and its container was not a `tablist`, leaving those roles orphaned.
  `SettingsDialog` had no Escape handler.
  Three things this settled, each of which will bite the next person otherwise:
  - **The key handler goes on the `role="tab"`, never on the `role="tablist"`.** `tablist` is a non-interactive
    role, so a handler there reports `interactive-supports-focus` — and it would be wrong regardless, since the
    key must act on the tab holding focus, not on whichever is selected.
  - **`tabIndex`/`onKeyDown` must be literal attributes.** These rules analyse source statically, so passing them
    through `{...tabProps}` leaves a fully correct control still reporting. Buttons happen not to trip it, but
    all three call sites are written the same way so the next `<div role="tab">` does not inherit a trap.
  - **A native `<dialog>` is not an option here.** It would supply Escape, the focus trap and `::backdrop` for
    free, but **jsdom 29 ships `HTMLDialogElement` without `showModal()`** — so none of that behaviour could be
    exercised by the dialog's 27 tests. Hand-rolled and tested beat native and untestable.
  The pattern lives in `app/src/shared/useTabListNavigation.ts` (roving tabIndex, arrows, Home/End,
  Delete-to-close, automatic activation) and is used by all three strips. `shared/useFocusOnMount.ts` replaces
  `autoFocus` for editors the user just revealed — the rule targets focus stolen on page load, which is the
  opposite case. **It fires on its own element's mount**, so the focused control must be its own component;
  inlining it in an already-mounted parent runs the effect against an empty ref, which silently broke both the
  focus *and* commit-on-Enter (Enter commits by blurring, and blur does nothing to an unfocused element).
- **[gated] An advisory step must report its own findings, not defer to an exit code.** InspectCode exits 0
  whether or not it found anything, so judging the step that way had it printing `pass` while **78** findings sat
  in `inspectcode.sarif` — report-only is only honest if the report is read, and it was not being read because
  nothing said there was one. `check.ps1` now takes the status from the SARIF result count. knip and jscpd were
  checked and do exit non-zero on findings (jscpd against the `threshold: 3` in `.jscpd.json`); coverage has no
  failure mode by design. **Verify this for any advisory tool that gets added.** InspectCode also excludes
  `bin`/`obj`, matching `.jscpd.json` — build output is generated, and analysing it once produced a dozen phantom
  XML errors from a corrupted artifact.
- **[gated] InspectCode sits at zero, and the rules that are off say why.** Once the 78 became visible they
  were triaged the same way the analyzer audit handled info-level Roslyn rules — each rule decided, not each
  occurrence. **64 were fixed** (needlessly-nullable locals and `out` parameters, redundant `!` after asserts
  that already narrow, a dead store, two unused locals, and six `?? f` guards on a `Path.GetFileName` that cannot
  return null for non-null input). **Seven rules are off**, each with its reason in
  `SynapticLens.slnx.DotSettings` — that file is the InspectCode counterpart to dialling a rule down in
  `.editorconfig`, and exists because the repo bans in-source suppressions, so the reason has to live somewhere
  visible. Two are ReSharper seeing something the runtime does differently (`init`/`set` accessors and positional
  record properties, both reached by `System.Text.Json`); three are house style the tool disagrees with (an
  explicit empty `default:` arm, `is string x` over `is { } x`, and the spelled-out `Status200OK` beside its
  explicit 404); two are the tool trusting an analysis the code deliberately does not — a nullability annotation
  on `HttpListenerRequest.RemoteEndPoint`, and the late-binding capture a test needs to pause an executor from
  inside its own first send. **A non-zero count now means something new arrived.**
- **[gated] Dead code is gated at zero in two languages, and coverage is the only thing left reporting.**
  InspectCode and `knip` are one group (`deadcode`), jscpd another (`duplication`), and all three are in the
  default set — each was promoted the moment it could hold at zero, which is the path this repo puts an advisory
  check on rather than leaving it advisory forever. Only `@vitest/coverage-v8` still reports, and its `-Advisory`
  reason says why it always will. **Which check gates is stated once, in `CONTRIBUTING.md` §6, and gated there**
  by `app/scripts/check-gate-inventory.mjs` — this bullet described all three as advisory for a while after they
  were promoted, which is the drift that guard now catches.
  - **`knip`** (ISC) — dead files, exports and dependencies across `app/src`, `electron/` and `scripts/`; the
    frontend counterpart to InspectCode, which the TypeScript migration made overdue. Run with `npm run knip`.
    It found a genuinely unused devDependency (`@testing-library/user-event`) and ten exports nothing imported,
    all since narrowed to module scope. Configuration is `app/knip.jsonc` — **`.jsonc` so each exception carries
    its reason**, since an unexplained exception cannot later be told from an oversight. Two mechanisms matter:
    `electron/settingsStore.cjs` is listed as an *entry* because `main.cjs` reaches it through a dynamic
    `import()` and a namespace access no static analysis can follow, and an export tagged **`@public`** is a
    deliberate keep — named API nothing imports yet, tagged at the site rather than in a central ignore list.
  - **`@vitest/coverage-v8`** (MIT) — `npm run test:coverage`, run as the frontend group's test step so one
    suite run yields both the pass/fail and the coverage verdict. **Gating**, against thresholds that live in
    `app/vite.config.js` and nowhere else. They are set under the measured figures rather than at them, which is
    what answers the original objection to a threshold — a number imposed *at* today's figure gets tuned down the
    first time a refactor moves a branch, while one with headroom only fires on a real slide. Baseline at
    introduction was **78.6% statements / 80% lines**. Coverage instrumentation roughly doubles `eslintI18nRule.test.ts`,
    which builds a real TypeScript program, so that test carries an explicit timeout — the default 5s measured
    the machine rather than the rule.
  (`eslint-plugin-jsx-a11y` is gated — see the accessibility rule above. Its published peer range caps at
  `eslint@^9` against this repo's ESLint 10, so `package.json`
  carries an `overrides` entry mapping its `eslint` to the root one. **That was verified, not assumed** — a probe
  confirmed the rules actually fire under ESLint 10 before the override was written, and a from-scratch lockfile
  resolution confirmed a fresh clone installs with no flag.)

## Duplication

- **[gated] Copy-paste duplication is gated at zero**, across **both** `src` and `app/src` — jscpd runs in
  `check.ps1 -Group duplication`, which is in the default gating set. Extract the shared code; do not paste it.
- **The tool reports; the script decides.** `.jscpd.json` sets `threshold: 100` deliberately so jscpd never
  fails on its own — the verdict is the **clone count** read from its JSON report. A percentage would grow
  headroom silently as the codebase grows: add enough un-duplicated code and new copy-paste fits under the same
  ratio. (Same reasoning as the InspectCode step reading its SARIF rather than an exit code.)
- **[convention] Only code formats are scanned.** `.jscpd.json` names its `format` list, and Markdown and JSON
  are not on it: the importers stamp one `*.provenance.md` per resource from a fixed template and the i18n
  catalogues are structurally repetitive, so both are near-identical by design. Measured on 2026-07-30,
  Markdown was the largest contributor to the duplication total and all of it was provenance files — scanning
  them measures the template, and under a zero-clone gate every build would fail. Before adding a format, check
  its files are written by hand. JSON cannot carry this reason beside the list.
- **Exceptions are config-level and carry a reason.** The allow-list is `$allowed` in `check.ps1`, one entry per
  file pair with a comment saying why — the same countable, argued form as `MayOpenSockets` and the
  colour-token file list. **jscpd's in-source `jscpd:ignore-start` / `ignore-end` blocks are banned**, for the
  same reason as `#pragma warning disable`: a local, invisible, uncountable suppression.
- **What earns an exception:** interface-conformance *shape* — what two implementations of one contract
  unavoidably look like once the logic is shared. Never duplicated logic. If extraction would hide the
  parameters that distinguish the two, say so in the entry and allow it; a gate that produces worse code has
  failed even while passing.
- **[gated] Every scanned file fits inside jscpd's size limits, and the limits are stated.** jscpd skips a file
  over `maxLines` or `maxSize` without a word and counts it as neither clean nor duplicated, so a green scan
  said nothing about the largest files — the likeliest to hold a copy. `app/scripts/check-jscpd-limits.mjs`
  runs ahead of the scan and fails when `.jscpd.json` leaves either limit to its default or any file the scan
  reads is over one. It reads the same inputs the scan does — the roots from `npm run duplication`, the formats,
  ignores and limits from `.jscpd.json` — so the two cannot disagree about which files count. Raise the limit or
  split the file; never leave one unscanned. **The roots stay on the command line**: jscpd resolves a `path` in
  `.jscpd.json` to an absolute one, which on Windows is a glob matching nothing, and the scan then reads no
  file and reports no clones. `check.ps1` fails a scan that read zero sources, and deletes the previous report
  first, so neither shape can pass.
- **[convention] `tests/` is not scanned.** jscpd is passed `src app/src` only. Test code legitimately prefers
  explicitness over DRY — a test that shares setup with another is harder to read in isolation, which is the one
  thing a failing test must be.

## Bypasses

Every gate needs a way out, or the first genuinely irreducible case gets it switched off entirely. The rule is
not *whether* a bypass may exist but **what shape it takes**: the cost of one is that somebody has to be able
to find it, so the shapes below are ordered most-visible first, and the most visible one that fits is the one
to use.

1. **A named allow-list in the gate’s own code** — `MayOpenSockets` in `TestsDoNotOpenSocketsTests`,
   `$allowed` in `check.ps1`’s duplication step. One entry, one reason, countable by reading the list.
2. **Config, scoped to a file or pattern** — the colour-token file exceptions in `eslint.config.js`, the
   `smoke/fixtures/**` `no-empty-pattern` exception, `.jscpd.json`, `knip.jsonc`.
3. **Config, per rule severity** — `.editorconfig` set to `none`/`suggestion` **with an inline reason**.
4. **Downgrading a whole check** — `-Advisory` in `check.ps1`, `continue-on-error` in a workflow. This is the
   **largest** bypass available, because it exempts the entire codebase rather than one line. It carries a
   reason *and* the criterion that would make it gating — the form jsx-a11y and jscpd were actually promoted
   under ("once it can hold at zero").


- **[gated] `-Advisory` takes the reason as its argument, not as a comment beside it.** `Invoke-Step`
  declares it `[string]`, so PowerShell's parameter binder rejects a bare `-Advisory` — there is no way to
  mark a check unable to fail without saying why. The text is printed in the end-of-run findings block and,
  when `GITHUB_STEP_SUMMARY` is set, appended to the run summary, because a finding nobody is prompted to read
  is the thing the analyzer policy above warns about. State the ending condition where one exists ("Ends when:
  a score baseline is measured") and say *permanent by policy* where it does not — the security steps will
  never gate, and that is a decision rather than a backlog item.
- **[gated] In-source, per-instance suppression is banned in every language.** `#pragma warning disable`,
  `[SuppressMessage]` (RS0030), `eslint-disable` in any form, `@ts-ignore`, `@ts-expect-error` and
  `jscpd:ignore-*` all fail the `no in-source suppressions (all languages)` step. The reason is the same one
  that always applied to C# and was simply never extended: a local, invisible, uncountable suppression cannot
  be reviewed in aggregate. `@ts-expect-error` is banned despite being self-policing — it errors once
  unnecessary, which is a real virtue, but it is still an escape that no list records.
- **[convention] A bypass states the condition that would end it, not a date.** "Until the Generator has a UI"
  is something a reader can check; "review in Q3" is a calendar event that gets skipped and then makes the
  list look reviewed when it is not.
- **[convention] Reach for the root cause first, and expect to find one.** Of the five in-source suppressions
  that existed when this policy landed, four had honest fixes: two dependency arrays that were simply
  incomplete (one needed `useCallback`, one needed two stable identities listing), and two `.mjs` helpers that
  needed `.d.mts` declarations. Only the fifth,
  Playwright’s load-bearing `async ({}, use)`, was irreducible, and it became a scoped config exception.
- **[gated] A warning that cannot fail is not a bypass, it is a rule nobody has to obey.** `npm run lint` runs
  with `--max-warnings 0`, so warning-severity rules gate like any other. Banning the suppression of a warning
  while the warning itself could not fail anything would have been theatre.
## Compatibility

- **[convention] There is nothing to be backwards-compatible with.** The tool is unreleased and has no
  consumers, and is assumed to stay that way for a while yet. A hosted repository, public or private, does not
  change this: it gives the project CI and pull requests, not users. The condition to watch for is a **tagged
  release**, not a repository. **Do not spend design on source or binary compatibility** — no
  deprecated members kept alive, no overloads preserving an old signature, no optional parameter justified by
  "existing callers". Rename outright, delete outright, change the API contract and regenerate `openapi.json` and
  `schema.d.ts` in the same change.
  Prefer whichever shape **forces a decision at the call site**. A required parameter makes every caller choose;
  an optional one lets a caller skip it without noticing, and that is not hypothetical here:
  `TransportFactory.Create` took an optional `CertificateStore`, every one of its callers omitted it, and
  TLS-by-thumbprint was inert on every transport until it was found by accident. The argument is now required.
  An explicit `null` is fine — it is visible in review; a default that hides the choice is not.
  Revisit once a remote exists and installers are distributed.

## Dependencies & licensing

- **[convention] Prefer Microsoft / .NET-Foundation and permissively-licensed OSS.** Packages are centrally
  managed in `Directory.Packages.props` (reference by name, no per-project `Version`). The assertion stack is
  deliberately first-party (xUnit + built-in `Assert`); mocking uses NSubstitute (MIT). The file-system seam is
  `System.IO.Abstractions` + `.TestingHelpers` (**MIT**, licence read from the package's own nuspec before it was
  taken) — the case for a library over five bespoke members is that the seam carries file *metadata*, which is
  where a hand-rolled fake goes subtly wrong and the tests quietly become fiction. Property-based input comes from
  CsCheck (**Apache-2.0**, no dependencies, licence read from its nuspec), referenced by `TestSupport` alone —
  a generator library rather than a test framework, so it leaves that project a plain library. The soak harness
  subscribes to the Api's hub with `Microsoft.AspNetCore.SignalR.Client` (**MIT**, Microsoft, versioned with the
  rest of ASP.NET Core), referenced by `tools/SynapticLens.Soak` alone. **The one non-permissive licence is
  `@axe-core/playwright` (MPL-2.0, as is the `axe-core` it carries), accepted because it is a devDependency used
  only by the smoke suite and never bundled into the app.** MPL's obligations are per file and attach to
  distributing axe's own files, which a test run that only executes them does not do. Nothing
  permissive does the job: axe is the engine Lighthouse and pa11y themselves run. `axe-core` was already in the tree
  through `eslint-plugin-jsx-a11y`. General preference: reach for an established library over a bespoke
  implementation where one fits.
- **[convention] Four dev scripts stay bespoke, and the reasons are recorded so they are not re-litigated.** The
  stack is otherwise ~90% mainstream (Vite/Vitest/React/Tailwind/ESLint/Prettier, xUnit/Stryker/jscpd/NetArchTest,
  react-i18next, axios, `@microsoft/signalr`, openapi-typescript, electron-builder, electron-store,
  react-resizable-panels, react-error-boundary — MIT, and the boundary a class component would otherwise be
  hand-written for), so what is left hand-rolled is a short list worth stating rather than rediscovering.
  `app/scripts/dev.mjs`: `concurrently` + `wait-on` was tried and **abandoned** — neither removes the conditional
  backend build, so the script survives either way, and three attempts at supervised teardown never stopped
  leaking Vite. That item's real value turned out to be a **bug** rather than a migration (`p.kill()` on a
  shell-spawned child never reached Vite or Electron; see `code-review.md`), fixed with `tree-kill` alone — one
  dependency, no restructuring. `app/scripts/check-i18n.mjs`: no clean 1:1 replacement, because `i18next-parser`
  is a catalogue *sync* tool and this gate verifies key *existence*. **Re-weighed when the gate gained its reverse
  direction**, which is the case that tool is closest to — a sync run does surface keys the source no longer
  names. It still does not fit: it has the same static blind spot for dynamic keys and no notion of this repo's
  `i18n-keys:` annotations, so every key built from a template would come back unused. Against 7 real findings
  that is dozens of false ones, and the allow-list absorbing them would be larger than the checker. `app/scripts/import-mdc-terms.mjs`: a
  dev-only OOXML read, where the candidate npm packages carry supply-chain noise out of proportion to a script
  run once per RTMMS release. `app/scripts/make-icon.mjs`: trivial and run-once.
- **[convention] The four deprecation warnings `npm ci` prints are electron-builder's, dev-only, and not
  removable here.** `inflight@1.0.6`, `glob@7.2.3`, `rimraf@2.6.3` and `boolean@3.2.0` appear on every install
  in every job. All four are in the **dev** tree, so none reaches a user; the lever is an `electron-builder`
  bump or upstream doing the work.
  **The tempting local lever is excluding `electron-builder-squirrel-windows`** — a non-optional peer of
  `app-builder-lib` that this project, building NSIS only, never uses. Traced 2026-09-22, it is worth far less
  than it looks: only `rimraf` arrives that way (via `temp` ← `electron-winstaller`). The other three come from
  `app-builder-lib` *itself* — `glob@7` and its `inflight` through `@electron/asar` ← `@electron/universal`,
  and `boolean` through the optional `global-agent` ← `@electron/get` — so they stay however the peer is
  handled. **And npm offers no way to drop one peer**: `--omit=peer` drops all 22 peer-installed packages,
  `@testing-library/dom` among them, which was measured and fails all 79 frontend test files at load. One
  warning of four, against the test suite.
  **Nothing can gate this**, which is why it is a convention and not a check: `npm audit` reports
  vulnerabilities rather than deprecations, and `package-lock.json` records no `deprecated` flag, so the
  install output is the only source and a gate would have to parse it.
- **[gated] Checks live in `scripts/check.ps1`; the workflows call it.** One definition of what is checked, so a
  contributor can run the whole gating set locally (`pwsh -NoProfile -File scripts/check.ps1`) and get CI's
  verdict — the same pattern `scripts/package.ps1` and `release.yml` already use for packaging. **The groups, and
  which of them gate, are listed once in `CONTRIBUTING.md` §6** rather than restated here: this sentence carried
  a three-group default set for two promotions, so `app/scripts/check-gate-inventory.mjs` now reads the groups,
  the default set and the advisory steps back out of `check.ps1` and fails `docs:check` when that table disagrees.
  A doc that only *mentions* a group — this one, `CLAUDE.md` — is held to nothing more than the group being real,
  the same tiering `check-rule-tags.mjs` uses for narrative docs.
  **`app/scripts/check-workflow-parity.mjs` fails the build** if a workflow runs a check the script
  does not, which is what stops the two drifting; provisioning and presentation steps are exempt *by name* in
  that file. Note the runner checks
  `$LASTEXITCODE` on every native call: those tools do not throw, so a naive runner reports green while a step
  failed, which is worse than having none.
- **[gated] A leaked secret is the one security finding that blocks.** `gitleaks` runs as a **pull-request gate**
  in `ci.yml`, not on the weekly schedule: a credential should be caught by the change that introduces it, not up
  to a week later, by which point it is in history and the remediation is rotation rather than a revert. It is
  the deliberate exception to the rule below, because a leak is not an upstream event about unchanged code — this
  repo committed it, it does not resolve itself, and there is almost nothing sensitive here, so a finding is
  exceptional and a false positive costs little. **Scope is the working tree** (`gitleaks dir` reads files on
  disk, so no full clone is needed); history scanning is deliberately not enabled, since gating the build on
  commits nobody has triaged is how a blocking check gets disabled. Locally the runner reports
  `SKIPPED - not installed` loudly rather than quietly passing, because a blocking check that silently skips
  hands out false assurance.
- **[gated] The working tree the scan reads is source, not build output.** `.gitleaks.toml` at the repo root
  excludes the generated set — the third instance of the exclusion InspectCode and `.jscpd.json` already carry,
  and shape 2 above. It is **scoping rather than a bypass**: CI checks out a clean tree and so never held that
  output, so excluding it makes the local corpus equal CI's and hides no finding CI would have reported. Without
  it the gate was red locally for something CI structurally could not reproduce, which is how a blocking check
  becomes one people learn to skip. **The scoping is self-checked, because it introduces two failures that look
  exactly like a clean scan**: a config lacking `[extend] useDefault = true` replaces the ruleset instead of
  extending it and matches nothing, and a mistyped pattern excludes nothing. `check.ps1`'s `secret scan
  self-check` step plants a credential on each side of the boundary and asserts no *tracked* file is covered by
  an exclusion. **Keep the CI pin near the version winget serves** — the workflow's claim is that a contributor
  runs what CI runs, and a ruleset gap makes that false without anything failing.
- **[convention] Every other security finding reports; it never blocks.** The whole `security` group in `check.ps1` is
  advisory, and `check.ps1` lists findings under their own "triage them" heading rather than burying them in the
  summary table. The reasoning is the one that put `NU1901`–`NU1904` in `WarningsNotAsErrors`: a vulnerability is
  published by a third party, at a time of their choosing, about code that has not changed — so a blocking scan
  lets an upstream event turn the tree red overnight with nothing to revert, and the fix is often a dependency
  bump you cannot make immediately. **Leaving the scans gating actively contradicted that**: for a while the same
  vulnerable NuGet package was a warning at build time and a hard pipeline failure.
  Findings are still **split into what ships versus build tooling**, because that is the first triage question.
  `brace-expansion` is the recurring build-tooling case: electron-builder pulls `minimatch` 3, 5 and 9 alongside
  10, so three majors of it ship at once and its advisories arrive once per line. Each line is pinned by a
  per-parent `overrides` entry in `app/package.json` to its own patched release, and a new advisory is cleared by
  raising those floors. **Forcing every copy onto the 5.x line breaks packaging** — brace-expansion 5 dropped its
  bare CJS export, so `minimatch@3` fails with `expand is not a function` inside `@electron/asar`.
  **Triage, do not silence.** A finding that reaches a user is work to do now; one in build tooling is judged on
  whether the build machine is actually exposed.
- **[convention] Prefer a lockfile refresh to an override.** Three of the four advisories found in this repo
  (`fast-uri`, `postcss`, `tar`) were fixed by `npm update <pkg>` alone, because every parent's range already
  admitted the patched version — no `overrides` entry needed, and nothing pinned that a future release has to
  fight. Reach for `overrides` only when a parent genuinely pins a vulnerable version, and then **scope it per
  parent** so each major keeps its own patched line rather than being dragged across a major boundary.
  **A pin in the lock file is not yet a genuine pin.** A locked intermediate can require the vulnerable version
  exactly while a newer release of it, which its own parent's range already admits, has moved off — refreshing
  that entry clears the advisory with no override, and `npm audit fix` reports the case as unresolvable. So
  check the intermediate's newer releases before concluding an override is needed. On 2026-09-09 js-yaml
  GHSA-2883-xcg3-v3hh, reached through `openapi-typescript` -> `@redocly/openapi-core`, was this case.
  **Crossing a major is right only when the vulnerable line has no patched release**, and then only after
  reading how the parent calls it. The `@electron/get` -> `global-agent` override is this case: `sprintf-js`
  GHSA-hp3w-g68c-fv3c has no fixed version, `global-agent` 3 reaches it through `roarr`, and 4 drops `roarr`
  entirely while keeping the one call `@electron/get` 3 makes — an argument-free `bootstrap()` reading the same
  `GLOBAL_AGENT_` variables, inside a `try` that already tolerates its absence. Removing the override brings
  the advisory back. **`i18next-pseudo` -> `i18next` is the same case, and the one that ships**: the parent is
  unmaintained and declares `i18next@^19`, a line with no release past GHSA-6jcc-5g8w-32mx, but it never loads
  i18next at runtime — only its `index.d.ts` imports `PostProcessorModule` — so the override maps it to the root
  copy (`$i18next`). That clears the advisory, leaves one i18next in the bundle, and types the plugin against
  the version that actually runs it; `pseudoLocale.test.tsx` is what shows the post-processor still works.
- **[gated] Restores are locked, not resolved.** `RestorePackagesWithLockFile` is on in
  `Directory.Build.props`, so each of the 18 projects carries a `packages.lock.json`, and `check.ps1` restores
  with `--locked-mode`. Central Package Management already pins *direct* versions; the lock files pin what those
  drag in, so the packages a build consumes are the packages that were reviewed. Without them a transitive
  dependency can differ between two restores of an identical tree — on a tool whose builds are the evidence
  behind a conformance claim, that is the wrong kind of quiet.
  **It fails rather than adapts**, which is the same bargain as the `openapi.json` freshness step: after
  changing a version, run `dotnet restore SynapticLens.slnx --force-evaluate` and commit the regenerated files.
  NU1004 names the package and the exact change, so the fix reads straight off the failure. Regeneration is
  byte-identical when nothing moved (verified), so the files churn only when a dependency actually does.
  **The eight `src` projects declare `<RuntimeIdentifiers>win-x64</RuntimeIdentifiers>` for the lock files'
  sake, not the build's.** `package.ps1` publishes the API and Worker self-contained, and that RID-specific
  restore writes a `net10.0/win-x64` target into the lock file of every project in the graph — all eight, not
  just the two published. Without the declaration a locked-mode restore rejects those files the moment anyone
  packages, so running `-Group smoke` would leave eight dirty files that break the backend gate if committed.
  With it, the target is present from the ordinary `--force-evaluate` and stays put. It is **empty** for a
  framework-dependent restore, so it costs no extra download — the cost is the declaration, not the packages.
- **[gated] Updates arrive by Dependabot; the licence check stays human.** `.github/dependabot.yml`
  configures three ecosystems — npm (`/app`), NuGet (`/`, reading `Directory.Packages.props` directly, since
  Central Package Management is supported), and the workflows' own actions. **Grouping is by blast radius, not
  by size of version jump**, because every pull request opened costs a full CI run plus a `windows-latest` smoke
  run: npm splits into what ships (`npm-runtime`), what only the gate sees (`npm-lint-and-test`), what shapes the
  packaged artefact (`npm-build`), and the script utilities — so a red batch names the kind of failure before it
  is opened, and the lockstep pairs (`vitest` with `@vitest/coverage-v8`, `playwright` with `@playwright/test`)
  are kept out of separate pull requests, where they could land mismatched. NuGet's two groups
  keep the coupled OpenApi trio moving together. A dependency is understood to land in the first
  group it matches, so catch-alls are written last — but **nothing is allowed to depend on that, or on any
  reading of how a pattern is matched.** **Every scoped npm package is named in full**, and
  `app/scripts/check-dependabot-groups.mjs` (inside `npm run workflows:check`) fails the build if one is left
  relying on a `@scope/*` wildcard. That is gated rather than trusted because it has already failed once, in the
  direction that looks fine: on 2026-08-22 `@vitest/coverage-v8` fell through to the catch-all while `vitest`
  came through this group, splitting the pair the grouping exists to hold together — and it took a week to see,
  because the only evidence is the pull requests a Monday actually opens. The two `dependency-type` groups take
  no explicit names and must not be given any: Dependabot ANDs `patterns` with `dependency-type`, so adding one
  would narrow the group to what it names.
  **Majors come separately because they need a changelog read — except the actions**, which are grouped whole
  including majors. That rule exists because a major can break something *quietly*, and nothing CI-only can:
  every action is first-party, none of it reaches the product, and a broken one means nothing runs and nothing
  merges, so "CI is green" is a complete verification there in a way it is nowhere else.
  **Actions are pinned to a full-length commit SHA, with the release named in a comment beside it** —
  `uses: actions/checkout@<40 hex> # v7.0.1`. A tag is a mutable pointer: whoever can push to the action's
  repository can move `v7` under every workflow naming it, and the next run executes different code with nothing
  in this repository changing. A SHA cannot move. **The comment is part of the pin, not decoration**: it is what
  Dependabot reads to know which release a hash stands for, and it rewrites hash and comment together, so the
  monthly grouped pull request still shows the version moving beside the hash. It names the full release rather
  than the major, because `# v7` would stay true while the hash moved. Rule 7 of
  `app/scripts/check-workflow-rules.mjs` refuses any other form before a push, and the repository setting
  *Require actions to be pinned to a full-length commit SHA* refuses it on GitHub. **Referencing a major tag is
  the cheaper shape and is wrong here**: first-party ownership makes a deliberate retag unlikely, not a
  compromised one impossible, and the readability a tag buys is what the comment already restores.
  **That completeness holds only for an action every run executes, which is a narrower set than "every action
  in `.github/workflows`".** An action inside a job gated off by a repository variable is verified by nothing:
  a green run never started it, so a major that broke it would ride in unobserved and surface on whichever
  later run first turned the toggle on. `mutation-comments` is the standing case — gated on
  `vars.MUTATION_REVIEW_COMMENTS`, unset, so its `download-artifact` has never executed here at all.
  `release.yml`'s `actions/attest` is the other, gated on the repository being public, so it runs nowhere
  until the project moves (`docs/reference/going-public.md`). Where an
  action sits behind such a gate, the grouped major is a proposal like any other and wants the changelog read;
  what the group buys is attribution, not verification.
  **`upload-artifact` and `download-artifact` are versioned independently, and their majors are one apart by
  design** — `upload@v7` pairs with `download@v8`, as `v6` did with `v7` and `v5` with `v6`, each pair
  published within seconds of the other. `download@v8` exists to support `upload@v7`'s direct unzipped uploads,
  and says so. So a differing major between the two is the matched pair, not drift, and a Dependabot cycle
  offering only the download half is offering everything there is.
  `Microsoft.OpenApi` ignores major bumps — it is pinned to 2.x deliberately for AspNetCore.OpenApi 10.x.
  **A Dependabot PR is a proposal, never an auto-merge**: no tool can tell that a version has moved behind a
  paywall, which is the one dependency rule here that has actually bitten. Note also that this file governs
  *scheduled* updates only — **Dependabot alerts and security updates are repository settings**, they fire when
  an advisory publishes rather than on the cadence here, and they are the half that responds to a published CVE.
- **[convention] A cycle's Dependabot proposals land as one hand-written change: the versions from the bot, the
  lock files regenerated, never taken from the bot branches.** Edit the version sources (`app/package.json`,
  `Directory.Packages.props`, `.config/dotnet-tools.json`), then run `npm install`,
  `dotnet restore SynapticLens.slnx --force-evaluate` and `dotnet tool restore`. **Taking the branches' locks is
  the tempting shape and it is wrong**: the versions are the whole content, so several branches' lock diffs
  conflict for no reason, and resolving that conflict is where a lockstep pair gets split. Regenerating
  resolves the tree once, and makes two checks the author's that the bot was doing. Diff the resolved versions
  against `main` — a caret range admits releases published after the bot cut its branch, so a package can land
  one patch past its proposal; say so and keep it, since pinning back would contradict the range beside it. And
  confirm no declared licence changed on any package that moved.
- **[convention] A batch that supersedes Dependabot's pull requests leaves them open.** Dependabot closes each
  itself on its next rebase once `main` carries the version it proposes; a closing keyword cannot, because
  closing keywords close issues and not pull requests. Closing one by hand is worse: Dependabot reads a pull
  request closed by hand as that update declined, and stops proposing it.
- **[convention] Vet the license on every add/bump — a provider moving a version behind a paywall is a blocker.**
  Ongoing, not one-time. Ecosystem precedents: FluentAssertions v8, MediatR, AutoMapper, Duende IdentityServer.
  Pin the last free version (as the security pins already do) or replace it — don't take the paywalled bump.
- **[convention] One commercial-vendor tool, dev/CI-only and pinned:** the JetBrains ReSharper CLI
  (`jb inspectcode`, pinned in `.config/dotnet-tools.json`) for solution-wide dead-code analysis. Free today,
  never shipped; re-evaluate only if *its* licensing changes.

## Keeping a method mutable

Stryker grades `Hl7.Core`, and a mutant that will not compile costs **its whole method** rather than itself:
the diagnostic lands at the *use* of a variable rather than inside the mutated node, so Stryker cannot blame
one mutant, rolls the method back, and reports a score computed over what survived that cull. The run stays
green. Two shapes cause it, and both have a cheap alternative.

- **[gated] A pattern variable is tested alone and read inside that test's body** — never joined to its own
  use by `||`/`&&`, and never read after a guard clause that a mutant can empty. `A is not T x || x.Y` becomes
  `&&` under mutation and `x` is then unassigned; `if (A is not T x) { return; }` loses its `return` to a block
  mutant and `x` is unassigned below. `if (A is T x) { … }`, or the pattern as a `for` condition, holds under
  both. `BaseStandardRules.ValidateParts` and `ValidateFieldRepetitions` are the worked examples.
- **[gated] A call whose `out` variable is read later goes in its own statement**, not inside a condition a
  mutant rewrites: replacing the condition with `true` removes the call, and with it the assignment — or the
  declaration itself. `bool ok = int.TryParse(s, …, out int code); if (!ok) …`. Initialising the variable
  instead is what `IDE0059` and `IDE0018` refuse, and both are errors here.

Gated in aggregate rather than per site: `scripts/check.ps1`'s whole-codebase mutation run fails when the
number of uncompilable mutants rises above a pinned ceiling, and names the files. A ceiling rather than zero,
because the rest are constructs no mutant of which can type-check — a target-typed conditional, a method group
in a LINQ call — and writing worse C# to please the tool is the wrong trade. `design.md` carries the figures.

## HL7 correctness

- **[convention] HL7 vocabulary → constants:** use `Hl7Segments` / `Hl7MessageTypes` (in `Hl7.Core`) instead of
  hardcoding `"MSH"`, `"ADT^A01"`, etc. Field *positions* are intentionally **not** constants (they'll become
  profile-scoped) — don't add them to `Hl7Segments`. The required-segment structure map (`Hl7MessageStructures`)
  is shared by the validator and the generator; deepen structure there so both inherit it at once.
- **[gated] The validation/ACK/framing/timing/generation behavior is specified in**
  [spec-conformance](../reference/spec-conformance.md). If you change any of it, **update the spec and the code in
  the same change** (§9 maps each rule to its source file), and back the change with a conformance test.

## The REST surface is a contract

- **[gated]** `openapi.json` (repo root) is the **generated** API contract — emitted on every backend build via
  `Microsoft.Extensions.ApiDescription.Server` (`OpenApiGenerateDocumentsOnBuild`), normalized from
  `SynapticLens.Api.json` by a post-target. **Never hand-edit it**; change the endpoints/DTOs and rebuild. The
  runtime endpoint `/openapi/v1.json` is **`#if DEBUG` only** (`MapOpenApi` compiled out of Release, physically
  absent from the packaged app); `AddOpenApi` stays unconditional so build-time generation still runs in
  Release/CI. CI fails (`git diff --exit-code -- openapi.json`) if the REST surface changed without committing the
  regenerated file. Debug and Release produce byte-identical output. The API serializes enums as **strings**
  (`JsonStringEnumConverter`) — request bodies use those string values (`"Tcp"`, `"Server"`, `"TimestampDelta"`).
- **[gated]** **A route is mapped in the `/api` group in `ApiEndpoints.MapSynapticLens`, and its handler returns
  `TypedResults`.** The group declares the refusal body (`RefusalProblem`) from the route's shape — 400, 404 and
  409 on anything but a GET, 404 on a path naming a resource — so an endpoint carries no `.Produces<RefusalProblem>`
  of its own. The one exception is a read that refuses through its query, which declares it with `RefusesWith`.
  `RefusalDeclarationTests` walks the generated document and fails an operation missing a refusal either rule
  calls for, or a read with a required query value and no 400; `docs/reference/design.md` (*Failure responses*)
  has why the rule is the route's shape rather than a list.

---

## Environment

Requires the .NET 10 SDK and Node, pinned by `global.json`, `app/.nvmrc` and `engines` in `app/package.json`;
those files hold the versions, so this section names none. The repository is public on GitHub with `main`
protected — every change lands through a pull request — and is not yet released, so expect churn.

- **[gated] A file holding a NUL byte is declared `binary` in `.gitattributes`.** Git calls a file binary as soon
  as it finds a NUL, and from then on shows no diff of it, so every later change to it goes unreviewed. The
  repository's own text checks skip such a file for the same reason, so it drops out of them too. A NUL in source
  is a raw control character, so write it as an escape (`'\0'`). A NUL in a genuinely binary type means its
  pattern is missing, so add it beside the others in `.gitattributes`. `check-binary-files.mjs`, in `docs:check`,
  fails on either, and reads the whole file, where git stops at the first 8000 bytes. `.hl7` is `-text` rather
  than `binary`: its segments end in a bare CR that must survive checkout, but it holds no NUL and diffs as
  text.
