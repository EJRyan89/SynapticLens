# Code Review Guidelines

_**A checklist, not a history.** Each entry is what to do or look for; the reason appears only where the rule
cannot be applied without it, and an entry carries everything needed to apply it — the incident that taught it is
not kept, because `git log` does not outlive the move to the public repository._

A checklist for reviewing a change to SynapticLens — whether you're reviewing someone else's work or re-reading
your own before it lands.

## What belongs in this file

**Only things the gates can't catch.** `tsc`, ESLint, the analyzers-as-errors build, `i18n:check` and CI already
fail on formatting, unused usings, missing keys, suppressions and contract drift. This file is for the traps that
pass every gate and still ship a bug.

Each entry earns its place by having actually bitten us. Add one when a bug gets through; delete one if a gate
starts catching it, and say which gate. **Write it as an instruction** — the shortest form someone can act on —
and add a clause of *why* only when the rule is unusable without it. Keep it short enough that people read it: a
200-item checklist is a 0-item checklist.

See also: [`coding-guidelines.md`](coding-guidelines.md) (the conventions — what to write) and
[`CONTRIBUTING.md`](../../CONTRIBUTING.md) §6 (the gates a change must pass). This file is the third thing: what
to *look* for.

---

## Correctness

- **Verify what the summary claims — run it, grep the artifact, assert it in a test.** "Should be" is not a
  finding.
- **A token scope declared for a step that usually does not run is widened on every run.** Workflow and job
  `permissions` cannot be conditional, so guarding the *step* leaves the wider scope in place for every run
  including the ones that use none of it. Put the condition on the **job**: a job-level `if:` is evaluated
  before a runner is allocated, so the job never starts and the scope never exists. The tell is a `write`
  permission next to a step carrying an `if:`.
- **A diff-scoped tool that finds no diff reports success.** Any filter that can select nothing — `--since`,
  `--changed-files`, a glob, a path allow-list — has a failure mode where it selects *everything away* and the
  tool exits 0 having checked nothing. "The tool ran" and "the tool checked something" are different facts, and
  only the first is in the exit code. **Assert the selection was non-empty whenever the inputs say it should
  be.** Stryker's `--since` discarded all 1,839 mutants inside a git worktree and exited 0 — 690 selected in the
  hub, 0 in a worktree of the same commit — so a required check reported green over zero verification on every
  feature branch. Nothing else could have caught it.
- **A scanner's size limit is a filter too, and the default one is invisible.** jscpd skips any file over 1,000
  lines or 100 KB unless told otherwise, and says nothing: `Hl7Validator.cs`, the largest source file by more
  than double, was never scanned while the duplication gate stayed green, and moving one rule family out of it
  surfaced two clones at once. **The biggest file is the likeliest to be over a limit and to hold a copy**, so
  a default cap removes exactly the files a scan most needs. When adopting a scanner, find its size, depth and
  count limits, state them in config, and assert the tree fits — `check-jscpd-limits.mjs` is that assertion.
- **A gate that reads a report from a fixed path must delete it before the tool runs.** Otherwise a run that
  writes nothing is judged on the last report left on disk, and that reads exactly like a verdict. Moving
  jscpd's roots into `.jscpd.json` made it scan zero files on Windows, and for half an hour every run — and
  every experiment built on one — read a report from before the change. Delete first, then also fail on zero
  inputs: a fresh report of an empty scan is clean too.
- **A tool carrying its own git implementation cannot be assumed worktree-aware.** A worktree's `.git` is a
  *file* pointing elsewhere, not a directory, and an embedded git library may resolve it to the wrong working
  tree and see no changes. Shell out to the git CLI, which handles it — every first-party script here does.
- **Isolation by naming is not isolation by exclusion.** Giving each run, worker or tenant a unique *name* for
  what it creates stops them confusing each other's things; it says nothing about concurrent writes to the
  shared thing that holds them. Ask which resource is actually contended. The smoke suite gave every worker a
  unique certificate subject and four documents concluded it had "no machine-global state left" — but
  `Cert:\CurrentUser\My` is one store whatever is named inside it, and two workers minting at once failed with
  `Access is denied` on the first CI run after eleven clean local ones.
- **A lock whose liveness depends on a heartbeat is void around a blocking critical section.** `proper-lockfile`
  and anything else with a `stale` timeout keeps its claim alive on a timer, and a timer cannot fire while the
  event loop is blocked — so a synchronous critical section (`execFileSync`, `readFileSync` in a loop, a busy
  wait) ages out its own lock while still holding it and lets a competitor in. The lock is present, correctly
  configured, and does nothing. Either keep the section `await`-ing, or use a primitive the OS releases on
  process death instead of a heartbeat. Nothing catches this: it passes every gate and fails only under load.
- **For a bug fix, write the failing test first and check it fails for the stated reason.** A fix without a red
  test is a guess.
- **Reproduce the reported symptom, not the nearest plausible thing.** Fixing an assumed cause ships nothing.
- **Plant against every guard. A passing guard is not evidence it works.**
  - Check the *planted site is reachable by the corpus* — a guard ranging over fixtures misses whatever they
    never enter.
  - Check the assertion excludes a **lazy-but-plausible wrong implementation**. An existence-or-in-range check
    cannot see a site returning a constant; a *relational* invariant can (e.g. "these findings must name
    *distinct* occurrences").
  - **Plant every stand-down both ways, and each half of a disjunction on its own.** A rule that defers to a
    stronger one is tested for *firing* far more often than for *deferring*, and a stand-down that never
    stands down reports each defect twice while every test passes. Splitting `Hl7Validator` into families
    turned every stand-down into an argument, which made them plantable, and the plants found three nobody
    exercised: the value set deferring to a profile constraint (a bad MSH-15 reported twice under DEC and
    IPEC), a positionally unsupported segment's fields being listed after it, and a half of one predicate
    that no catalogued profile can reach. Force each answer `true` and `false`; where it is `a || b`, drop
    each side alone — a profile pinned by both halves passes with either missing.
  - **A plant must reach every test project's copy of the assembly, not just the first one built.** Each test
    project keeps its own `SynapticLens.Hl7.Core.dll` in its own `bin/`, so building one project against the
    planted source and then running the others with `--no-build` tests them against the *unplanted* library. It
    reads as a clean pass: a measurement of narrowing the MSH-9 pin reported every suite green while the
    conformance suite, run against a whole-solution build, failed five tests. Build the solution after planting.
  - **Plant a before/after guard from a clean tree.** A guard comparing the working tree before and after a run
    ignores a file already dirty when the run began, so a plant made on a dirty tree is invisible to it by
    design and proves nothing. It also never exercises the clean-tree path, the ordinary run and the one where
    an empty result is easiest to get wrong: `Get-DirtyTrackedFiles` has to return `, $paths` because PowerShell
    unrolls an empty array to `$null`, and only a clean-tree run reaches that.
  - Check the plant **compiled and ran**. Filtering output through a grep that matches test failures but not
    build errors turns "nothing failed" into a false all-clear — `error IDE0004` is a build failure that an
    `error CS` grep misses. Keep every parameter live — `… || true ? a : b` — so the plant is the only thing that
    changed.
  - **Expect the analyzers to refuse the most natural plants, and read that as a finding rather than an
    obstacle.** Neutering a rule tends to strand whatever fed it, and the style rules are errors here: a field
    left unread is `IDE0052`, parameters a short-circuited method no longer uses are `IDE0060`, a constant
    nothing compares against is `IDE0051`, and a cast made redundant is `IDE0004`. Each is a **guard stronger
    than the test being written** — that form of the regression cannot reach `main` at all — so note which
    mutations the compiler already covers, then re-plant in a form that *does* compile (keep the orphan alive
    with a discard, or invert the comparison rather than removing it) to find out what the test itself is worth.
    Both halves matter: a plant that will not build has proved something about the build and nothing about the
    test, and recording it as "caught" conflates the two.
  - **Where the plant lands through a generation step, check the artifact changed, not just the source.** A
    planted importer whose run dies before writing leaves the previous output in place, and the test then passes
    against unplanted data — reading exactly like a guard that does not work. Re-read the generated file, or the
    counts it reports, before believing either outcome.
  - Check the oracle can **reach the code**: a suite that never navigates to a panel cannot guard it.
  - **A plant that fails to fail is the finding.** Chase it; never treat it as permission to move on.
  - **A mutation survivor inside a static initializer is not evidence of a missing test.** Stryker switches a
    mutant on at runtime, after the type has already loaded, so code that runs once from a static field — every
    embedded-resource loader here — never executes the active mutant and reports it as surviving. Settle it with
    a *compiled* plant before writing a test: `IheMessageProfiles`' field-component mapping survived three Stryker
    mutants while the same change, compiled in, failed three conformance tests.
  - **A survivor the build would refuse is not a missing test either, and the report cannot tell you which it
    is.** Stryker builds the mutant without the style analyzers this build treats as errors, so a mutation that
    strands a member comes back as `Survived` rather than as a compile error. Measured 2026-09-21 while
    triaging `BaseStandardRules` and `MdcCodingRules`: of 17 survivors, **2 do not compile here at all** —
    dropping `IsCodedComposite(datatype)` from the coded-composite guard leaves it unused (`IDE0051`), and
    emptying `MetricOf`'s guard block leaves an `out` parameter unassigned (`CS0165`). Writing a test for either
    is writing a test against code that cannot reach `main`. **So apply a survivor by hand and build before
    believing it**, the same discipline the bullet above asks of a plant — the triage run that settles which
    survivors are real costs a build each and is the cheap half of the work.
  - **Budget for equivalent mutants rather than treating the list as a to-do.** In the same 17, **4 were
    equivalent**: a guard whose two exits both lead to code that is unconditionally silent for those inputs
    (`ReportObservationValue` returns on an empty repetition; `IsMalformed` returns false for a datatype it does
    not know), and a sentinel substituted for `string.Empty` where the only use is an inequality against a
    literal that neither value equals. **11 of 17 were real**, which is the ratio to expect: driving a survivor
    list to zero means writing tests that assert nothing.
- **Check that a mechanism *reaches* what it claims to check, separately from what it concludes.** A rule about
  an element that never resolves is **silent, not failing**, so "no findings" is not evidence the traversal works.
- **Write the characterisation test for a mechanism before layering a new rule on it**, and assert both halves —
  the finding fires on a bad value *and* stays silent on a good one.
- **When analysis stands down, say so.** A fallback that checks less and reports nothing makes a worse input look
  like a better one: the report shortens exactly when confidence drops.
- **Never let `catch` substitute an empty collection.** `[]` is a real answer as well as a failure marker, so the
  caller cannot tell "nothing there" from "could not look". Make failure its own state — **and keep its cause.** A
  boolean flag passes `SILENT_CATCH`, because the body sets state, yet renders a 500 and an unreachable backend as
  one sentence and tells the console nothing. Hold what the catch received beside the flag, render it through
  `useFailureText` with the component's own sentence as the fallback, and hand it to `reportError`.
- **A decoder that handles the named cases of a format handles a subset of it.** XML has five named entities and
  an unbounded set of numeric character references, and a `replaceAll` chain over the five looks complete because
  the common cases are all named. RTMMS writes the apostrophe in a UCUM code as `&#39;`, so `[arb'U]` was imported
  as `[arb&#39;U]` in **112 of 443** units and `MDC-UcumUnitMismatch` reported a disagreement against every
  message that spelled it correctly — a false finding in a shipped rule, which is worse than a silent gap. Ask
  what the *format* permits rather than what the sample contains, and **resolve the escape of the escape last**:
  decoding `&amp;` first turns a literal `&amp;#39;` into an apostrophe the cell never held.
- **Imported data is only as checked as something that reads it.** That defect sat in a green build because
  nothing consumed the column beyond comparing it to a message — and a comparison that fails is indistinguishable
  from a message that is wrong. It surfaced the moment a *parser* was pointed at the same values. When importing
  a field, find something that must reject a malformed one.
- **A sentinel a real measurement can also produce is not a sentinel.** Discriminate on something outside the
  value — a count, a flag, the presence of the input.
- **Never let a DI singleton hold a per-request fact.** A constructor-injected collaborator is fixed for the
  process lifetime, so anything varying per caller must arrive as a parameter. The failure is silent: every
  caller gets a plausible answer to someone else's question. A default-valued constructor argument is the tell.
  The oracle is one input analysed under **two** targets, asserting the answers differ.
- **Check lifecycle: can a thing be started twice, or replaced while running?** A registry with `Add` needs
  `Remove`; replacing a live worker must stop the old one first; start should be idempotent — **and the test of
  "already started" and the claim are one step under one lock, with the claim taken before anything is built.**
  A test of the field the start assigns lets two starts both pass while the first is still building, and the
  second assignment orphans the first. The oracle is a second start made from inside the factory the first calls.
- **Code after `builder.Build()` in `Program.cs` runs under `WebApplicationFactory` too.** The integration suites
  execute the top-level statements for real, past `StartAsync`, so anything there that touches process-global I/O
  (stdin, the console, a signal handler) belongs to the test process as well, and a failure is silent: a reader on
  a closed stdin stops every in-process app at once, and one on a console swallows keystrokes. Gate it on the app
  having bound a real socket (`app.Urls.Count > 0`), which `TestServer` never does. And do not give the app an
  `await using` scope on its declaration: the build-time OpenAPI generator halts the program by throwing after
  `Build()` and then reads the service provider, so a scope that disposes on the way out breaks the build.
- **A field assigned *after* the resource it names is acquired is a leak with a window.** Acquire into a local,
  then publish under a lock guarded by a disposed flag, and make whichever caller loses close what it opened.
  Both socket-holding transports had this: the listeners were bound and *then* assigned, so a dispose landing in
  between read the empty field, stopped nothing, and left a live socket with no reference to it. Nothing serial
  can see it — every test disposes an endpoint that finished binding — which is why it was found by reading a
  diff rather than by a gate. **The oracle is the ordering with the timing removed**: dispose, *then* listen
  enters the same branch deterministically, so the fix is testable without a stress loop or a test-only seam.
- **A failure that belongs to the listener must be decided before it binds, never per connection.** A
  per-connection handler rightly swallows what one peer does — a botched handshake, a reset — so anything
  resolved *inside* it that belongs to the whole listener, such as the certificate it presents, fails into that
  catch on every connection. The endpoint binds, the row reads `Listening`, and every peer is closed without a
  word. Resolve it in the start, where `ListeningPort` carries the failure to whoever is waiting, and pass it
  down. **The tell is configuration read inside a catch-all.** The oracle is a pair: the start fails, named, on
  the listener's fault, and a peer's fault drops that peer while the next one is still served.
- **Two callers writing one status field settle on whichever finished last. Cancel first, then write, and let
  the canceller own the field.** A start reporting its outcome and the stop that interrupted it are separate
  writers on separate threads, so the same user action reports differently run to run. Make the interrupting
  caller cancel *before* it writes, and have the other check that token inside the lock it writes under: a run
  that finds itself cancelled says nothing, because the stop is the newer fact. Two halves are easy to miss.
  **A cancellation is not a fault** — and it arrives by more than one route, since a token cancels and a
  disposal cancels what the start is awaiting — while a timeout or a genuine failure must still be reported, so
  a blanket catch swallows exactly the answer the start exists to give. **Consult the run itself — its identity
  or its own token — not the field holding it**: a restart replaces that field, and a loop unwinding late would
  read the new run's, find it live, and report the old run's failure over the new run's state.
- **Two fields a reader must see together are one reference, swapped whole.** A state and the gate it implies,
  written one after the other, leave a window in which another caller pairs the new state with the old gate: a
  resume completed the gate a pause was replacing, and the run waited forever while reading `Running`. Hold them
  in one immutable record replaced by compare-exchange, and **compare the exchange's result with
  `ReferenceEquals`** — a record's `==` is value equality, so losing to an equal-valued phase reads as winning.
  Where a check, a write and a call the run answers on its own thread go together, hold one lock across all
  three and write the status first, so the run's answer is the later write.
- **A status and the reason explaining it are one fact: write the reason first, both under one lock, and read
  the descriptor under that lock too.** Setting `Error` and *then* working out the reason leaves a window in
  which a listing shows a failed thing with no reason, and a listing is exactly what a failure event makes the
  renderer fetch. Compute the reason before touching state, write the pair under the lock, raise the event after
  releasing it, and take the same lock where the pair is read; a reader outside it can pair the new status with
  the old reason even when the writes are adjacent. `StreamInstance.ReportFailure` and `ReceiverEndpoint`'s
  descriptor do this. Test the order the way the loop-exit trap below does, from a callback inside the gap:
  an exception whose `Message` getter reads the descriptor catches the wrong order on every run.
- **A cancellable loop has two exits and only one of them is finishing.** Cancellation normally leaves through
  an `await` that throws, so the code after the loop never runs — but if the loop *condition* also tests the
  token, a cancellation landing between the last iteration and the next test ends the loop **normally** and
  falls straight into the completion path. `ScheduleExecutor` announced `Complete` for a run the operator had
  stopped, claiming every message was sent. Put an explicit `ThrowIfCancellationRequested` after any loop whose
  condition reads the token, so both exits settle the same way. The window is a few instructions wide, so a
  sleep cannot test it — **drive it from a callback the loop raises synchronously inside the gap** (here, the
  per-loop event), which makes it deterministic.
- **Before widening the states a transition accepts, check the object can actually perform it.** Adding a state
  to the set a stop promotes to `Stopped` is one line and reports a stop that did not happen: a Server-role
  stream waiting for a peer held a bound socket and no runnable, so there was nothing for the stop to stop.
  Whatever a status is *about* has to be owned by the thing reporting it — which is why the listening endpoint
  and the token holding its accepted channels moved onto the instance rather than staying locals of the method
  that opened them. A status that is tidier than the truth is worse than the one it replaced.
- **A caught exception's `Message` is not prose, however carefully the message was written.** Returning
  `ex.Message` to a user ships whatever the framework adds to it: `ArgumentException` appends
  `(Parameter 'spec')` and offers no accessor for the sentence without it, so a refusal composed for a reader
  arrived in the UI naming an argument that reader never passed. Stripping it at the catch is string-surgery on
  a format .NET localizes and does not promise — **give a user-facing refusal its own exception type**, whose
  message is the whole message — a `RefusalException` — and let the host answer *that* rather than a base class.
  Mapping a built-in type is the second half of the same bug: `ArgumentNullException`, a dictionary's
  `KeyNotFoundException` and an internal `InvalidOperationException` would all be shown to a user as though they
  were answers. A test that asserts only the status code sees none of this; **assert the body**.
- **A wall-clock limit on a check makes its verdict depend on how busy the machine is.** A regex match timeout
  counts elapsed time, not work, so a thread descheduled mid-match throws where the same input passes on an
  idle machine — and nothing catches it, because the limit was written for a pathological pattern that never
  arrives. It passes every gate and every rerun, and fails only in a loaded full run. **Bound the work, not the
  time**: `RegexOptions.NonBacktracking` matches in linear time and needs no timeout, and an input-size limit is
  deterministic where a clock is not. When a timeout is genuinely needed, decide what the check reports when it
  fires; an uncaught one is not a verdict.

## Tests

- **A channel must deliver a chunk across reads, never truncate it — a test double or a production one.** A
  socket hands back what did not fit the reader's buffer on the next read. A double that copies what fits and
  drops the rest passes every test whose messages are small, and hangs the first one that is not: a message
  larger than the codec's 4 KiB buffer loses its MLLP end block, and the receiver waits for a frame that never
  closes. The symptom — a hang, a missing notification — reads like a receiver bug. A double that loses bytes
  loudly (`ScriptedChannel` throws when a chunk does not fit) is safe; one that loses them quietly makes every
  test above it fiction for inputs its author never tried. `DuplexChannel` keeps the remainder for the next read.
  **A production channel has the same trap and it is quieter**: a channel that buffers a whole body and copies
  only what fits one read, under a codec that takes that read as the message, parses, acknowledges and captures
  a fragment with no error anywhere. One read is never a whole message; a codec reads until the channel reports
  0, and a limit is a named refusal rather than a short copy.
- **Polling suits a state that arrives and stays; a transition that passes through wants observing at its
  edge.** `Wait.Until(() => x.Status == Running)` samples every 25ms, so it can only see a status that persists
  longer than that. A Server-role stream with a one-message schedule is promoted to `Running` by its first send
  and to `Complete` when the schedule finishes — two consecutive handler invocations, microseconds apart with a
  substituted codec — so the poll saw it only by luck. **No timeout fixes this**, and reaching for one is the
  tell: a longer guard buys more chances to observe a state, not a longer state to observe. Latch the value
  inside the event that causes the transition (`instance.MessageSent += (i, _) => seen ??= i.Status`) and the
  race is gone rather than narrowed. Ask which kind of state a flaky wait is watching before changing its
  timing.
- **A timeout tightened to make an *absent* reply cheap must not straddle a send that expects one.** The two
  needs are opposite: a negative assertion wants the wait short, a positive one wants it long enough for a slow
  machine, and a timeout short enough for the first reads a merely slow reply as absent. `ReceiverTests`'
  no-acknowledgement case built one `MllpCodec { AckTimeoutMs = 500 }` and used it for both the NE/NE send that
  must go unanswered *and* the follow-up that must be answered — green on every local run, `expected AA, got
  NoAck` on a loaded `ubuntu-latest` runner. Scope the tightened value to the send it was chosen for and let the
  answered one keep the default. The tell is a knob set for one assertion and then reused by another asserting
  the opposite; the codecs are stateless per call, so a second instance costs nothing.
- **`findBy*` resolves when the element exists, not when the async update that fills it has landed.** A
  `<select>` renders empty and is populated when its fetch resolves, so
  `const p = await screen.findByTestId('msg-type'); expect(p).toHaveValue('ADT^A01')` is racing that second
  update — it passes on a fast machine and fails when anything slows the run. Wait for the *state* instead:
  `await waitFor(() => expect(p).toHaveValue(...))`. **v8 coverage instrumentation is the usual thing that
  exposes it**, which makes this a class of bug that a green `npm test` will not show you and
  `npm run test:coverage` will: `GeneratorWorkspace` failed roughly one coverage run in three while passing
  450/450 without it, and passing 3 of 3 in isolation. **A bare `findByTestId` used as a readiness barrier
  before `fireEvent` races the same way**: the click lands on a control the update has not enabled yet, does
  nothing, and the failure surfaces as a later `findBy*` timing out on a result that was never requested. Wait
  for the state the next action needs. `GeneratorWorkspace.test.tsx`'s `untilTheTypesArrive` waits for the type
  select to be enabled, which is the same render that chooses a type and enables Generate. Delaying the mocked
  fetch by a few tens of milliseconds shows whether the wait is right: every test that only raced it fails.
- **Pin a published value against an independent literal.** A comment saying "don't change this without updating
  the spec" is a wish, not a guard.
- **Never assert a constant against itself.** `Assert.Equal(Codes.GapCapped, warning.Code)` passes whatever the
  value becomes. Production code uses the constant; the *expectation* is a literal.
- **Two dictionaries keyed differently look identical at the call site, and mixing them up fails silently.** A
  profile's `FieldUsage` is keyed by segment *name* (`OBX`) and only for names mapping to one definition;
  `DefinitionFieldUsage` is keyed by *definition id* (`OBX_PCD`). Iterating both and treating every key as a name
  produced entries no message segment could ever match, so half of a stand-down never fired — and nothing
  reported that, because a stand-down that does not fire just means an extra finding somewhere nobody was
  looking. When two collections of the same shape have different key vocabularies, translate explicitly and say
  which is which; do not concatenate them.
- **A shared allow-list is scoped to its callers, so widening it changes rules the diff never mentions.**
  `Hl7PrimitiveTypes.IsMalformed` judges `NM` and `SI` and leaves the date types alone *because its caller is the
  profile rule, where a profile's own `format` constraint already reports them*. Base scope needs dates judged,
  and the tempting tidy-up — one method, four types — would have made the profile rule report every malformed
  date twice. Two methods, each naming which caller it is for. Before widening any predicate, list its callers
  and ask what each one already has covered.
- **A test asserting a *silence* can pass against code that never implements it.** Check the fixture can even
  reach the branch. `Component-Required` skips a field carrying HL7's explicit null `""`; the first test used
  `PID-3`, whose type requires only component 1 — which the null itself fills — so it passed with the exclusion
  deleted. Only a type requiring a *later* component (`MSG`) exposes it. Planting is what finds this, and it is
  the one class of test where a green run proves nothing at all.
- **A response assertion can pass only because the collection was empty.** `ImportFromFilePathTests`
  deserialized `validationResults` without the string-enum converter every other Api test class declares, and
  was correct for as long as that list had nothing in it. The first fixture to earn a finding turned a passing
  test into a `JsonException`. If a test reads a response type that *can* carry enums, give it a fixture that
  does.
- **Adding an export to a partially-mocked module silently un-mocks it.** New members fall through to the real
  implementation — for a subscription module, a real connection inside a test. Vitest reports these as
  **unhandled errors beside a green run**, so watch the error count, not the pass count.
- **Establish mock implementations in `beforeEach` (`mockReset()` then `mockResolvedValue`).**
  `vi.clearAllMocks()` clears calls but **not** `*Once` queues or overridden implementations.
- **Module-level state leaks between tests and no reset touches it.** Assert on something the test itself
  created — capture the id a call returns rather than expecting a label like `'Simulator 1'`.
- **Never assert an elapsed-time upper bound, and never sleep to arrive somewhere mid-run.** That tests the
  machine. Reproduce suspected flakes by running in a loop with more busy threads than cores.
- **A flake that clusters on one branch is saying something a timing fix will bury.** The `stream-lifecycle`
  smoke flow failed two of four Windows executions on one branch on 2026-09-04 and none of five on other
  branches the same day — Fisher exact p ≈ 0.17, which is suggestive and not significant. It *did* have a real
  timing defect, and fixing that removed the failure mode without ever explaining why it fired there and
  nowhere else; no path was found from that branch's diff to a flow it does not touch. So **start from the
  clustering, not the timing**, and know the shape that made this look closed: two failures at *different*
  assertions reaching the *same* terminal state, which is what let one green re-run read as confirmation. An
  all-time pass rate is not the comparison either — the suite grows and the runners vary by the hour.
- **A test timeout calibrated on an isolated run is calibrated wrong.** `check.ps1`'s frontend group runs
  `npm ci` every time, by design, so the gate always takes the cold path — freshly written `node_modules`,
  nothing in the OS file cache, 44 files competing for it. A test is slower in a warm full suite than alone and
  several times slower again cold, and two tests failed against limits that looked generous. **The suite
  default in `app/vite.config.js` is calibrated for that cold path rather than vitest's warm-cache default**, so
  the ordinary case is covered without anyone discovering it by failure. Raise a *specific* test above it only
  after timing it on the cold path, as `eslintI18nRule` does — in a full suite after `npm ci`, never on its own.
- **`npm test` passing while `check.ps1` fails is a signal, not noise.** It means the difference is the run's
  shape rather than the code, and the two candidates are the `npm ci` above and cross-test interference. Capture
  the failing step's whole output before theorising; a first guess here blamed an Electron binary download that
  a later check ruled out, and the wrong fix looked plausible for two commits.
- **Say so when the failure mode lives only in the real app** (StrictMode, a live socket, a packaged build)
  rather than implying the test covers it.
- **Pair a component only with an *independently implemented* partner.** Two ends reading the same constant fail
  symmetrically and the round trip still agrees with itself.
- **Bound the work so the end state is stable** rather than trusting a poll to land well. An assertion against a
  changing quantity can be true momentarily and mean nothing.
- **Make teardown non-blocking, or a hang is reported as a timeout and hides the real failure.**
  `net.Server.close()` waits for open connections — track and destroy the sockets. (`closeAllConnections()` is
  `http.Server`, not `net.Server`.)
- **Anchor query regexes.** `/ADT/` also matches "Save **ADT** to library"; `/^ADT/` does not. Don't assert on
  text that legitimately appears twice.
- **New UI text can break a locator in a suite that never mentions the component.** A panel added above another
  inherits its scope, so a repeated phrase resolves an existing query to two elements and fails on strict mode.
  Reproduce the locator's *value*, not its wording — an oracle anchored to `/^0 errors?$/` collides only with
  the zero form.
- **A test fixture reaching outside its isolation must clean up *before* it runs, not only after** — a runner
  kills the process on timeout, so `finally` never executes. **Scope that cleanup to what the run itself
  created**: matching on a family name deletes a live sibling's residue too. Prefer a unique per-run identity,
  removal by exact id, and reaping only what is provably dead (already expired), never a staleness heuristic.
- **A rule that stands down in favour of a stronger one is only observable where the stronger one is silent.**
  Assert there. "The thing it governs is accepted" passes whether the rule works, is mis-wired, or is absent.
- **An imported profile's constraints only run for a message it *matches*, so they cannot police the
  wrong-message-type case.** Write the accepts-its-own-transaction-and-nothing-else theory before wiring.
- **Read reference messages from C# consts with explicit `\r`, not off disk.** The stored `*-Message.txt` files
  are LF-terminated and HL7's separator is CR, so a message read from one parses as a **single segment** and
  places against any structure. Print a segment count before trusting a measurement over those files.
- **Reconcile a generator's output against an independently written count.** An importer that silently drops rows
  looks identical to one whose input had fewer.
- **Check the *source*, not the generated file, when a test's justification is "the source says X."** Otherwise an
  importer defect becomes the thing the suite protects. Prefer a fixture whose absence is semantically obvious
  over one that merely happens to be empty today.
- **Before acting on a counterexample, ask whether it is reachable.** A guard asserting more than the truth finds
  inputs nothing can produce, and the failure reads exactly like a defect. The answer decides between fixing the
  code and narrowing the claim.
- **Assert the field index in a finding, not merely the rule id.** An off-by-one in a hand-written HL7 fixture is
  invisible: the message parses, the rule stays silent, the test passes for the wrong reason.
- **Where a field has a richer optional form, at least one fixture must use it.** A suite whose fixtures all
  write the short form tests the short path only, and every rule keyed on the field goes unexercised against the
  form real senders use. MSH-9 may be `CODE^EVENT` or `CODE^EVENT^STRUCTURE`; every fixture wrote two components,
  so required-segment checking — keyed on `CODE^EVENT` but called with MSH-9 verbatim — silently did nothing for
  every three-component message, and **the more conformant the message, the less of it was validated**. Nothing
  reported: an unmatched key means "unknown type", and an unknown type is deliberately not checked. Ask it of
  each optional component, repetition and qualified identifier the rule touches, not of the field as a whole.
  **The trap runs both ways, so test both spellings wherever both are admitted.** Embedded profiles are keyed on
  the *qualified* type, so the same shape of lookup found nothing for IHE PIX's `ADT^A01` — a spelling its own
  catalogue entry admits — and the feed's whole usage went unchecked for it, while every PIX fixture happened to
  write three components. The sign to look for is a key built from one spelling of a field whose other spelling a
  pin, a list or a profile says is fine.
- **A field the fixtures never populate is a field the suite never checks — including the one you are adding.**
  Every generator guarantee theory built from spec *defaults*, so a new optional property arrives with zero
  coverage while the suite stays green. Add the *populated* variant of the guarantee in the same change, and
  check **which target carries its weight**: PID-13 written the way it reads (`PID-13 = 5551234`) draws three
  errors from our own validator under DEC and ACM — the PCD profiles type it as an `XTN` whose component 1 is
  not supported and whose components 2 and 3 are required — while the PcdCommon theory beside it stays green,
  because that profile publishes no PID at all.
- **A document parse that carries state across pages attributes rows to the wrong owner, and a row count looks
  right either way.** Validate *structurally* — sequences dense from 1, no duplicates, identifiers consistent —
  and make the importer refuse rather than warn. Every extraction defect in the HL7 table import was found by
  those checks and none by reading the output: a wrong column key made every table parse to zero
  **successfully**, and a centred header silently folded 40 segments' names into the neighbouring column.
  Include a **floor** on the result (`only N segments found; the standard defines ~135`), because "produced
  nothing, exit 0" is the failure a validator of *contents* cannot see. And add a check that values are drawn
  from a known vocabulary: a truncated `varies` → `varie` passed every structural rule in an otherwise perfect
  row.
- **A guard asserting more than the truth reads exactly like a real defect.** Before acting on 154 failures, ask
  whether the rule is right: HL7 reuses one `ITEM#` across segments for the same element, by design, so
  "identifiers are unique" was the bug and "one identifier names one element" was the invariant.
- **A new validation rule that fires on the publishers' own reference messages is wrong until proven otherwise.**
  Generalising `Field-Length` from the imported tables reported eight of them — because the tables are v2.5.1's
  and the default target is v2.6, where `OBX-2` must hold a 3-character `CWE` against v2.5.1's 2. Data sourced
  from one edition does not license a rule under another; check which target the corpus actually uses before
  wiring imported data into a verdict.
- **A corpus assertion made only under each message's own profile can be silenced by that profile.** The thirteen
  reference messages are validated against profiled targets, and every base rule stands down on a field the
  profile binds — so a base rule can be badly wrong on exactly the fields the publishers exercise and the corpus
  will still pass. A truncated Table 0119 lost the standard's own `ORC-1` of `RE`, and the profiled assertion
  said nothing because PIV binds `ORC-1`. **Assert against `new Hl7Standard(target.Version, [])` as well**, and
  state the expected findings there rather than expecting none — the profiles legitimately extend HL7's tables,
  so "exactly the `OBX-2` of `PL` the PCD profiles add" is the assertion with teeth.
- **Touching untested code means adding tests in the same change.**
- **Prefer NSubstitute to hand-written fakes.** Documented exception: `ITransportChannel` — its
  `ValueTask<int> ReceiveAsync` cannot be arranged without tripping CA2012/VSTHRD110, and suppressions are
  banned. Hand-fake it and say why.

## Frontend

- **State kept from hub events is re-read on every connect, the first included — not only on a reconnect.** The
  hub does not replay, and the gap before the first connection is as real as a drop: an instance can send or
  receive while the renderer is still negotiating. Every renderer test passes regardless, because a test's fake
  connection is up before anything happens, and the feeds once stayed at zero on a slow WebSocket upgrade while
  every check was green. A view that builds state from events reads the backend on mount and in `onConnected`
  (`api/signalr.ts`), and merges what it reads with what is pushed by key, since the two overlap. A test of such a
  view holds the order "the instance produces, then the hub connects" — `useLiveFeed.test.tsx` has the shape.
- **`aria-modal="true"` is a promise to a screen reader, not a focus trap.** It tells assistive technology the
  page behind is inert and does nothing to the keyboard: Tab still walks off the last control onto that page,
  and closing still drops focus to the top. A dialog that moves focus in on open, closes on Escape and passes
  `jsx-a11y` can still have both faults, and the settings dialog had both. Every modal goes through
  `shared/useDialogFocus.ts`, and `keyboard.spec.ts` is what notices when one does not.
- **A click handler on a row is a control only a mouse can use.** A `<tr onClick>` reads as working in every
  review and every renderer test, which click it, while a keyboard user can neither reach the row nor scroll a
  container full of them. Rows that open something are a grid with a roving Tab stop (`MessageFeed`). axe reports
  the scroll half only once there are enough rows to scroll, which is why its flow scans populated screens.
- **The preload bridge belongs to whatever page the window shows.** A link, a redirect, or a file dropped onto the
  window — which Electron navigates to by default — puts another page behind `window.synapticLens`, with the API
  token and every handler. The navigation lock in `electron/windowSecurity.cjs` is what stops that, and it assumes
  the app has no outbound link and one window. A change that adds either — an "open the HL7 spec" link, a pop-out
  viewer — passes every gate while handing the bridge to a page that is not the app; route it through the main
  process (`shell.openExternal` behind a handler, a second window with its own lock) instead. Registering a handler
  outside the sender check is gated (`coding-guidelines.md`).
- **A `.catch` on a bridge call catches the call, not the work behind it.** Read what the main-process handler
  actually does before trusting the renderer's catch: `saveSettings` resolves once the main process holds the
  value, and the write to disk happens later from a timer, so a failed write must be sent back over its own channel
  (`persist-failed`); `shell.openPath` never rejects at all — it resolves to the operating system's error message,
  or `''` — so its answer has to be read. A catch on either reports nothing, ever, and passes every gate.
- **A side effect inside a `setState` updater runs twice under StrictMode.** An updater must be pure, and
  StrictMode calls it twice in development to prove it: a `saveSettings` made there is two IPC saves per change,
  and the second is the one nobody sees. Move the effect to a `useEffect` keyed on the state. **A "skip the first
  render" ref does not fix it the other way round** — StrictMode reruns a mount effect with its refs kept, so the
  second run passes the flag and saves the hydrated defaults over a file the user never replaced; compare against
  what was last saved or read instead (`SettingsProvider`).
- **A write-behind store with no flush on exit drops its last change.** A debounced write is a window in which the
  caller has been told "saved" and the disk has not: anything that can end the process inside it — a quit, a
  relaunch — loses the change with no failure to report. Whatever owns the timer also owns a `flush` that the exit
  path calls (`debounceSave`, from `before-quit`), and a test that drives both with a fake clock.
- **Never cache a promise that can reject as the thing every later caller awaits.** A memoised start promise that
  failed once fails every subscription made afterwards, silently and for the app's lifetime. Cache the object,
  start it separately, and make a failed start a state something can see and retry (`api/signalr.ts`).
- **A `cancelled` flag in a ref-guarded mount effect throws the work away under StrictMode.** The guard stops the
  replayed mount from starting again, and the first mount's cleanup has already set the flag, so the only run there
  is finishes and discards its result — in development only, with every test green. Ask whether the component is
  mounted *now* (a ref a mount effect sets and its cleanup clears), and undo what a run that outlived a real unmount
  made (`useWorkspaces`).
- **Clearing a view when the selection changes does not stop a request already on its way from filling it back
  in.** An effect is guarded by its cleanup; a command started by a click has none, so its answer lands after the
  clear and reads as the new selection's — the Validator's verdict did, under a sidebar highlighting the source
  the user had moved to. A command whose answer fills a view takes a turn from `shared/useLatestRequest.ts`, and
  whatever changes the selection supersedes it. Every test that resolves requests in order passes without it; the
  test that catches it resolves the first after the second pick (`test/deferred.ts`).
- **A `<StrictMode>` passed to `renderHook` as the `wrapper` does not replay effects.** `reactStrictMode: true` does,
  which puts StrictMode at the root as `main.tsx` has it. A restore test written with the wrapper passed against the
  bug above.
- **Route hub subscriptions through `trackSubscriptions`.** An `await`ed subscription resolving *after* the
  effect's cleanup ran is never torn down — StrictMode's double-mount then duplicates every row.
- **Pair `memo` with stable props** — per-instance buffers, `useMemo`, `useCallback`. It only skips when props
  are referentially equal, so memoizing a component whose rows/columns/handlers are rebuilt every render buys
  nothing. **`MessageFeed` shipped in exactly that state and nobody noticed for months**: the rows and columns
  were carefully stabilised (bucketing, `useMemo`) while `onRowClick` stayed an inline arrow in both views and
  `headerExtra` was JSX built inline in `FeedPane`, so the memo skipped nothing at all. Two props out of five
  were enough to defeat the other three. **Count every prop, not the ones the design talks about** — and note
  that a *rendered* prop like `headerExtra` is as much an identity as a handler is.
  The trap is invisible to every gate and to the eye, so assert it: a column's `render`/`value` is only invoked
  while the table is laying out, which makes `vi.spyOn(REGISTRY_COLUMN, 'value')` a render counter. Drive a
  batch into an *unrelated* source and assert the spy is not called (`StreamViews.test.tsx`, "does not
  re-render the selected feed when an unrelated stream receives a batch").
- **Never unit-test geometry — jsdom has no layout engine and every rect it reports is zero.** Alignment,
  overflow, wrapping, sticky positioning and anything reading a bounding box need a real browser (the Vite
  preview, or the smoke suite).
- **A flex row of unbounded items pushes its trailing controls off screen.** A flex item's minimum width is its
  content, so a row of tabs or chips will not shrink: its labels wrap, and whatever follows it in the row — an add
  button, a settings button — is laid out past the edge, unreachable and with no error. Give the growing part
  `min-w-0`, `truncate` its text with the full value in a `title`, make it the only element that scrolls, and keep
  controls that must stay reachable *outside* it with `shrink-0`; a popup inside a scrolling element is clipped by
  it. Check it at the window's minimum size with more items than fit — the `tab-bar-overflow` smoke flow does.
- **Never parse a controlled numeric input with `|| fallback`.** `onChange={(e) => set(parseFloat(e.target.value)
  || 1)}` rewrites every prefix that is not yet a non-zero number — the empty field, `0`, `0.` — on the keystroke
  that produces it, so `0.5` cannot be typed. Use `shared/ui/NumberInput`, which holds the text as typed and
  commits only what parses. A test has to type a prefix at a time to see it: a single `fireEvent.change` to the
  final value passes either way.
- **Keep Tailwind class names literal.** The scanner reads source text, so `sm:grid-cols-${n}` is never generated
  and the style silently vanishes. Use a lookup map of whole class names.
- **Make "selected" visually distinct from hover — and do not expect the background to do it.** Both have been
  `bg-surface2` twice. Holding every foreground a row carries to AA also bounds how far the background can sit
  from the hover surface, and on this palette that bound is under 1.3:1 in both themes: a background legible
  enough to gate is too close to hover to read as a different state. Distinctness comes from a marker — the
  `border-accent` bar on a selected feed row — which also survives greyscale and a reader who cannot separate
  the two hues. **And check what the distinguishing background does to the text on it**: a selection surface is
  the worst case for every foreground a row carries.
- **A style expressed as an alpha blend is invisible to a token-based check.** `bg-accent/20` went unmeasured
  for exactly as long as it existed, because the contrast gate reads `--name: #hex` declarations and a blend is
  not one. Give anything that lands behind text a token. **A blend that happens to pass is the same defect**,
  because it starts failing silently the day a muted count is added to it. `no-restricted-syntax` refuses a
  `bg-` class with an opacity modifier, so what is left to look for is a blend reached another way: `opacity-*`
  on a surface, a gradient stop, an inline `style`, or a background composed where the lint cannot read it.
- **A rule that lives inside a test can only ever judge what the build can see.** The AA policy — which tokens
  are surfaces, which is text, and `RENDERED_ON` — sat in `themeContrast.test.ts`, which made a palette a user
  authors at runtime unjudgeable by construction, the same way an alpha blend was unmeasurable by a check that
  reads `--name: #hex`. It moved to `shared/themeContrast.ts` so the gate and the settings panel ask one
  module. **When a rule gains a second caller, move the rule, not a copy of it** — two definitions of "legible"
  can both pass while disagreeing, and nothing reports that.
- **State applied by JavaScript after the first paint is a flash, even where the same state applied by CSS is
  not.** The settings provider hydrates synchronously precisely to avoid a theme flash, and that was enough
  while every theme was a static `[data-theme]` block. Custom palettes are inline properties written in code,
  so applying them in an effect shows one frame of the base — the bug the synchronous path exists to prevent,
  reintroduced by a feature rather than by the loader. Ask what paints the state, not just when it is read.
- **The background an element sits on may be inherited, and an inherited background has no class to grep for.**
  Three separate records — the contrast gate's own comment, `design.md`, and the backlog item — all measured the
  selected feed row against `--surface`, because the sticky `<thead>` carries `bg-surface` and it is the only
  background class anywhere near the table. The rows inherit `--bg` from the app shell, four components up,
  through containers that paint nothing. Resolve the surface by walking up the tree or by reading
  `getComputedStyle` in a real browser; do not infer it from the nearest `bg-*` in the file.
- **Measure a colour against every background it can land on, not the one you had in mind.** `--ok`, `--warn` and
  `--err` cleared AA on `--surface` and were below it on `--surface-2` — the raised surface a feed row takes **on
  hover** — which is where the ACK badge lives, the one place the colour *is* the information. A palette is a set
  of pairings, not a set of values, and "it passes" without naming the background is not a result.
- **Do not gate a pairing that cannot occur.** The converse of the above, and the reason the contrast gate carries
  a per-token background declaration: holding the raw view's syntax colours to `--surface-2`, a surface
  `MessageViewer` never renders on, would have forced two of them darker to satisfy arithmetic about a background
  nothing paints behind them. Narrow the check to what the UI can actually produce, and name the component that
  establishes it so the narrowing can be re-checked.
- **An empty response body is `""`, not nothing — and `??` only skips null and undefined.** axios hands over
  `""` for a bodiless response, so `response.data ?? err.message` keeps the empty string, a blank check
  rejects it, and whatever comes next renders it: `toMessage` showed every bodiless 500, 405 and framework 400
  as two quote characters. It stayed hidden because `dotnet run` launches in Development, where the exception
  page supplies a body; a Production launch — the one Electron makes — does not. Test a failure path with an
  empty body *and* with the body the real launch mode sends, not only with a sentence.
- **Derive counts and lists from the single source of truth**, not a hardcoded literal beside it.
- **Check a UI action leaves the app's state complete** — importing a source without selecting it makes the user
  click the same thing twice.
- **Two controls side by side assert a relationship.** Check the claim holds for *every combination the UI can
  produce*, not the default one, and derive the menu from the same fact the backend rejects on.
- **Tightening the API's CORS policy changes what the SignalR client may send, and nothing reports it.** The
  client sends credentials by default; a policy without `AllowCredentials` refuses that negotiate from every http
  origin, so a client left at that default receives no live event in a renderer served by
  Vite. The failure is quiet — `trackSubscriptions` reports it to the console and the UI simply stops
  updating — and every renderer test mocks the hub. When the policy or the client changes, open a workspace in a
  browser and confirm `negotiate` answers 200; `signalr.test.ts` pins the client half.
- **A registration only the real backend validates is invisible to a mocked test.** Type the frontend value from
  the generated contract so the failure moves to `npm run typecheck`; otherwise only `-Group smoke` sees it.
- **A hover- or focus-driven text swap must not change its element's height.** A line that grows when the pointer
  is on a control and shrinks when it leaves moves everything below it at the moment the pointer is travelling
  somewhere else — usually to the button the panel ends with. Playwright hit-tests the button, the pointer leaves,
  the line collapses, and the click lands where the button was: the symptom is a dead control, with the click
  reported as delivered and no error anywhere. Give the swapping element a fixed height sized to its longest
  content. Only `-Group smoke` sees this, and it presents as a mystery rather than a layout bug.
- **An `sr-only` input is visible to Playwright and unclickable by it.** Hiding a control's real `<input>` behind
  a styled label keeps the role, the keyboard and the accessible name — the right trade — but `sr-only` leaves a
  1×1 box that passes the visibility check and then fails the hit-target check, because the label covers it. The
  smoke driver clicks the **label**, and loses `check()`'s idempotence in doing so, so it guards on `isChecked`.
  Only `-Group smoke` sees this.
- **Prose composed on the server can only ever be English.** A display name in a response is one no locale can
  translate. Send the id and name it in the renderer's catalogue — as `TargetWarning` does with its kind, and
  `GET /api/hl7/profiles` with its profiles. The seam that leaves is an id with no catalogue entry, which renders
  as a raw key with every gate green: `i18n:check` now holds the catalogue and the code to each other in both
  directions, but neither of them knows what the *server* implements, and a dynamic key's annotation is written by
  whoever just forgot the entry. Assert that direction too, from the side that owns the ids.
- **A declaration that is scoped wider than the thing it declares stops being a check.** `i18n:check` collected
  `i18n-keys:` annotations per *file*, so one annotation vouched for every dynamic key in it — including an
  unrelated call naming a different key family, which was therefore never declared at all, and four live keys
  whose enumeration was incomplete. Nothing failed, and the missing ones rendered as raw keys. An annotation now
  has to match the shape of the key it vouches for. When a gate takes a declaration on trust, check that the
  declaration cannot be satisfied by something standing near it.
- **A scanner over a format must not scan the field that declares the format.** HL7's `MSH-2` *is* the encoding
  characters, so those four characters are data — and one of them is the escape character. The raw viewer
  tinted them as delimiters, which renders a field's own value as punctuation between fields, and a scanner
  that also looked for escape sequences would open one inside the header. Lift the declaring field out
  **before** the scan, not after. Every gate passes either way; the only way to see it is to look at an MSH
  line, and the fix has to be asserted from the negative side (*no component mark on this line*) because the
  characters are still on screen.
- **A greedy delimiter-run needs a bound that is not "the next matching character".** The same scanner paired
  two stray escape characters in different fields and swallowed the separator between them into one coloured
  run. The bound that works is the format's own grammar — no delimiter inside an escape sequence — and the test
  for it needs *two* stray escape characters with a delimiter between: a single one passes with the guard
  removed, which is how the first version of that test shipped green against a defect it was written to catch.
  Plant the defect and watch the test fail before believing it.
- **Syncing state in an effect is usually a missing `key`.** Remounting does the reset for free and cannot get it
  half-right. Where state must survive, store the value *with* the id it was fetched for and derive by comparing,
  rather than keeping a second piece of state in step.

## Dev vs. production

- **Make dev-only surfaces physically absent from the package**, not merely hidden — the backend compiles
  `MapOpenApi` out of Release; the frontend gates on `import.meta.env.DEV`.
- **Gate every part together.** Hiding the control is not enough if the machinery still runs — a stale persisted
  setting will reach it.
- **Verify absence in the built artifact**: `npm run build && grep -c <marker> dist/assets/*.js`. Tree-shaking is
  not a given; a package without `sideEffects: false` ships anyway.
- **Assert an API failure's body in Production, not the test host's default.** `WebApplicationFactory` and
  `dotnet run` both run Development, where the developer exception page answers an unhandled throw with a stack
  trace — while the packaged app, launched with no environment, answers the same throw with an empty 500. A
  failure-body test on the default host passes over exactly the bug the user sees; `UseEnvironment("Production")`.

## Migrations & removals

- **Ask what happens to state saved by the previous build.** Persisted sessions and settings outlive a refactor —
  an unknown type must be skipped and filtered on restore, not rendered.
- **Check what a "cleanup" is actually wired to, not what its name suggests.** "Analyze capture" promotes a
  capture into the source library; removing it with the analyzer would have cut the receive-then-replay loop.

## Checks & tooling

- **A check that compares an artefact against a library's list of names cannot see what the list does not
  name.** Walking the names alone passes anything extra in the artefact: Electron can add a fuse before
  `@electron/fuses` names it, and a fuse with no name is never compared. Walk the artefact too, and fail on
  anything in it the vocabulary has no entry for — `fuseMismatches` refuses a wire longer than its names.

- **A check that walks the disk from the repository root reads every task worktree nested in the hub.** Each
  tree under `.claude/worktrees/` is a whole checkout of another branch, and a walker that skips only names
  (`node_modules`, `bin`) reads it as the hub's own files — `check-ai-config.mjs` reported each tree's
  `CLAUDE.md` files as missing from the guidance table, failing `docs:check` in the hub whenever a tree existed.
  Stop at a directory holding a `.git` entry (`isOtherCheckout` in `app/scripts/lib/worktree-layout.mjs`), or
  take the list from `git ls-files --cached --others --exclude-standard`. A tool that reads the disk itself —
  `gitleaks dir` is one — needs its own exclusion, anchored at the scan root, since a tree's own path holds the
  same segment. **CI never has a tree, so only a local run in the hub can show the leak**; check it with one
  there. The reverse trap is a doc reference to a gitignored path: it resolves on the machine that has one and
  fails in a clean clone.

- **A hook keyed on tool names misses the same action taken through another tool, and a gate that pins its
  matcher pins the gap too.** A `PreToolUse` hook on `Bash` alone does not see a `git switch` run through
  `PowerShell`, which the desktop app on Windows offers first, and a gate holding the matcher string exactly
  keeps a tool from being dropped while making the missing one a build failure to add. When a hook guards an
  *action*, list every tool that can take it — each shell, each file editor — and check the tool list of the
  runtime the sessions use, not the one the hook was written against.

- **A loop that allocates on every pass turns a mutant into a killed runner, not a killed mutant.** Mutation
  testing deliberately breaks loop conditions and increments, so every `while` is run to infinity by something;
  what decides whether that is harmless is the **body**. A body that only spins hits Stryker's timeout and is
  reported as a `Timeout`. A body that appends — `list.Add`, a `StringBuilder`, anything allocating — exhausts
  the machine first, and on a 2-core runner it takes the agent with it: the job is reported as
  `The runner has received a shutdown signal` / `The operation was canceled`, which names neither the cause nor
  the file. **Scan first and append once** (`AddRange(Enumerable.Repeat(x, n))`), so the same mutants spin
  harmlessly and the timeout does its job.
  - **It will not reproduce locally, and the local pass is what makes it convincing.** A workstation has the
    headroom to reach the timeout, so the run goes green with a `Timeout` or two in the summary — which reads
    like noise. The same selection then kills the runner. `IheMessageProfiles.Order` passed locally and took
    down two CI runs.
  - **Read the timeout count, not just the verdict.** `Timeout: 2` against a comparable run's `Timeout: 0` is
    the signal, and the mutation report names the line. A diff whose mutants time out is worth a look at the
    loop body before pushing.
  - **The cancellation looks like everything except what it is.** Elapsed time and mutant count are the
    tempting explanations and both were wrong here: a 67-mutant run passed where a 32-mutant one died twice,
    and a 1486-mutant run had passed at the same concurrency. Compare a failing run
    against a *passing* one field by field rather than reasoning from its own log.

- **A checked-in generated file needs a gate that regenerates it and diffs — and every gate around it will
  agree it is fine.** `app/src/api/schema.d.ts` is generated from `openapi.json`, and only the contract had such
  a gate. So a change that regenerated the contract without re-running `npm run api:types` left the frontend
  typed against a contract the backend no longer served, with the whole set green — **`typecheck` most of all**,
  because a stale generated file is internally consistent and simply wrong. It had already happened on `main`
  when the gate was written. Four things generalise:
  - **Ask what the file is generated *from*, and whether anything compares the two.** A generator's output is a
    cache of its input. Checking it in is fine; leaving nothing to invalidate it is what makes it a lie.
  - **A gate over names is not a gate over shapes.** Comparing the contract's schema and path names against the
    file needs no install and catches a renamed or added type — and passes every time a property is added to an
    existing one, which is the drift that actually happens. Prefer running the real generator over asserting a
    property of its output that is cheaper to check than to trust.
  - **Regenerate-and-diff can pass by not running, so delete the file first.** If the generator is ever
    repointed or broken, comparing the committed file against itself reports clean forever. Removing it first
    turns that into a failing diff, and it is the same shape as `Assert-DiffMutantsWereSelected` in the mutation
    group: whenever a check's evidence is produced by the step being checked, assert the evidence exists.
  - **Where the source cannot be committed, no gate can regenerate — so the change has to.** The HL7 tables are
    generated from licensed PDFs the repository may not hold, so CI can never re-run the importer. A change to
    the importer's logic regenerates every output it affects in the same change, and the regenerated diff is
    explained table by table before it lands: a fix whose output was not regenerated ships the defect it fixed,
    and the next re-run inherits an unexplained diff. Keep the importer's list of what it refused uncapped — a
    truncated report is a silent drop.
- **When a job is skipped, ask what each of its *steps* validated — not what the job is called.** A CI filter
  that skips work selects at job granularity while what it protects is per-step, so "documentation cannot break
  the code checks" was false in four places at once: `docs:check` sat in the frontend job, the skills `npx` grep
  in the backend job, and two more still do — Prettier formats Markdown, so `format:check` owns `app/**/*.md`,
  and the conformance suite regenerates and diffs `docs/reference/conformance-traceability.md`. Two fixes, and
  which one applies is worth deciding rather than defaulting: **move the step** into the group that owns the
  subject, or **narrow the filter** so a file another gate reads is not covered by it. Enumerate before
  skipping, and check the reverse direction too — a `.md` under a code tree, a generated file with a prose
  extension.
- **A conditional skip is only as good as the thing that still runs, and both halves fail silently.** Nothing
  reports "the one job that was supposed to cover this stopped invoking it", and an emptied check group still
  reads as gating to an inventory gate counting non-advisory steps. If a skip is justified by another check
  existing, gate that the other check is *invoked* and that it still *contains* what it is vouching for —
  `check-docs-scope.mjs` and `parityRunsTheScript` are the two instances here. Put that guard somewhere the
  skip cannot reach: a guard inside the group it protects vanishes with it.
- **Turning a loud failure into a skip moves the failure, it does not remove it — so the new condition must
  fail on the ambiguous case.** `mutation-comments` used to fail its `download-artifact` whenever `mutation-diff`
  wrote no report, which happens legitimately: mutation is scoped to `Hl7.Core`, a C# change elsewhere takes
  `check.ps1`'s skip path, and the `if: always()` upload then produces no artifact at all (`if-no-files-found`
  defaults to `warn`). Gating the job on a `has_report` output fixes that, and quietly introduces a worse
  failure — the output is computed from a copy of the Stryker output path, so if that path ever moves the
  condition reports `false` and the job stops running for **every** pull request, saying nothing, where before
  it failed and named the artifact. The shape generalises: whenever a condition's `false` covers both "nothing
  to do" and "we looked in the wrong place", split them. Here the step errors when a report exists anywhere
  else under `tests/`, so `false` is left meaning only that nothing was written. Ask what the new condition
  reports when the thing it inspects has moved, and make that case the one that shouts.
- **A fact's *runtime* wording is the copy a person acts on, and the one nobody reviews.** `check.ps1`'s lock
  failure told a blocked user that `-Group smoke` "can run alongside anything" — false, since two smoke runs
  serialise on the certificate store — while the header comment eight lines above it stated the same fact
  correctly. That is not luck: a reviewer reads the code and its comments, and a string inside `Write-Host`
  reads as chrome. The wording nobody reviewed is the one delivered at the exact moment somebody is deciding
  what to do, which is when being wrong costs most. Applies to any error message, `--help` text or gate failure
  output: when a change makes a claim more precise, grep for the claim's *user-facing* phrasing too, because
  correcting the comment and leaving the message is the shape this takes every time.
- **A PowerShell script does not stop on a failed native command, and `$ErrorActionPreference` does not make
  it.** `dotnet`, `npm` and `git` never throw — they set `$LASTEXITCODE` and return — so `Stop` at the top of a
  script buys nothing for the lines that matter. `package.ps1` had four unchecked native calls and reported the
  wrong thing every time: a refused `npm ci` surfaced as `'vite' is not recognized` four steps later, and a
  publish that produced nothing ran on to an **installer with no backend inside**, because
  electron-builder downgrades a missing `extraResources` source to a warning. The tell is a native call whose
  failure you have only ever seen as a *later* step's confusing message. Fix it at the script level with
  `$PSNativeCommandUseErrorActionPreference = $true` rather than per call — but **guard that the preference
  exists**, because assigning it on a pwsh that lacks it creates an ordinary variable and does nothing, which is
  the same silent absence you were fixing. A script that must *continue* past a failure to report several
  results is the opposite case and checks by hand; `check.ps1` is that, and the entry below is its hazard.
- **A multi-command step in `check.ps1` reports only its last exit code.** `Invoke-Step` reads `$LASTEXITCODE`
  once, after the whole scriptblock, so `generate; git diff --exit-code` reports **pass** when the generator
  fails and the diff then finds nothing to compare. Check each native call that can fail, and return early.
- **A wildcard in a config file is a claim about matching that nothing local can test, and it fails in the
  direction that looks configured.** `.github/dependabot.yml` listed `@vitest/*` in the group holding `vitest`,
  which reads as covering `@vitest/coverage-v8`. It did not: on 2026-08-22 the two went out in separate pull
  requests, the scoped one falling through to the trailing catch-all, splitting a lockstep pair that the
  grouping exists to keep together. Nine of the twelve scoped packages had their lane decided this way. Three
  things generalise beyond Dependabot:
  - **Ask where the behaviour is observable.** Here it is only in the pull requests a scheduled run opens —
    weekly — so a wrong fix costs seven days to discover and a regression is invisible for just as long. A
    pattern whose effect you cannot see today is worth replacing with something exact even when you believe it
    works.
  - **Do not resolve it by simulating the tool.** A local model of first-match assignment predicted the correct
    lane for the package that had already gone the wrong way, so re-running that model would have confirmed a
    bug. When the mechanism is in doubt, the fix is to stop depending on the mechanism, not to model it harder.
  - **Then gate the property, not the mechanism.** `check-dependabot-groups.mjs` never asserts what a wildcard
    would match — it asserts that no scoped package *depends* on the answer. A guard that encoded the glob
    semantics would be as wrong as the assumption it replaced.
  - **The groups hold a lockstep pair together only for minor and patch updates.** Majors are left ungrouped on
    purpose, so a major of `vitest`/`@vitest/coverage-v8` or `playwright`/`@playwright/test` arrives as one pull
    request per package, and the npm entry's `open-pull-requests-limit: 5` can keep the partner's from opening
    at all. On 2026-09-14 `@vitest/coverage-v8` 5.0.0 arrived alone although it declares an exact peer on
    `vitest` 5.0.0. Take a lockstep major only with its partner, raising the partner by hand when its pull
    request has not opened: `check-dependabot-groups.mjs` checks one group and one range, which says nothing
    about majors.
  - **A gate that resolves an ambiguity is still modelling; only one that forbids the ambiguity is not.** This
    is the same entry's own sequel, and it cost a second round. The fix above was believed to have settled the
    lanes, and did not: on 2026-08-24 `eslint` — *unscoped*, matching `eslint*`, the first pattern of the first
    group — landed in the `dependency-type: development` catch-all anyway, as did `@types/react-dom`
    on 2026-08-27. So the defect was never about scoped globs; the previous round fixed a real but secondary
    mechanism and read the symptom's disappearance as a cure. Two things to carry:
    - **Look for the overlap, not the winner.** Every devDependency was claimed by its own lane *and* by the
      catch-all — 29 of 45 dependencies claimed twice — so the config's correctness rested entirely on
      precedence. The question "which group wins?" has no safe answer; the fix was to make it unaskable by
      giving the catch-all explicit patterns, so each dependency is claimed exactly once.
    - **The replacement gate had the bug inside it.** `resolvedGroup` returned `claims.exact[0] ?? claims.type[0]`
      — an encoding of "an exact name beats a dependency-type claim", i.e. precisely the precedence `eslint`
      disproved. Its header truthfully said it did not model *glob* semantics, and that sentence is what made it
      read as safe. When writing a guard that says it avoids modelling a tool, check every line that picks
      between candidates: that is where a model hides.
- **A check that installs nothing cannot import anything, and running it the ordinary way is what hides
  that.** The `parity` group does no `npm ci`, so a script it runs sees `node_modules` on a developer machine
  and none on the runner: `import … from 'yaml'` is green locally and `ERR_MODULE_NOT_FOUND` in CI. The trap is
  that the *normal* way to test the fix — run the check — installs the very thing that masks the bug, so local
  green carries no information. **Before adding an import to anything under `app/scripts/`, ask which group
  runs it and whether that group installs.** This is now gated by `check-parity-imports.mjs`, which walks the
  parity scripts *transitively* — both times it was broken, the offending import was in a `lib/` helper rather
  than in the entry script. It was gated only after the rule, stated plainly in two file headers, was broken
  twice: **a convention that is only written where you would look afterwards is not a control.** To prove a fix
  of this shape, copy the files to a directory with no `node_modules` above it and run them there.
- **When a composition root picks an implementation by platform, the local gate and CI run different code — so
  a green local run says nothing about the other branch.** `CertificateSources.For(…, isWindows)` is unit-tested
  on both branches, but `Program.cs` passes `OperatingSystem.IsWindows()`, so a full local `check.ps1` on Windows
  only ever wires the Windows source. `FileCertificateSource.List()` threw on a directory that did not exist —
  which is every fresh install — and `GET /api/certificates` answered 500 on Linux while 21 of 21 checks passed
  locally. Backend Checks caught it, and nothing local could have.
  - **Ask which branch your gate takes**, and treat the untaken one as unverified however thorough the run was.
    The endpoint-level consequence is the part unit tests miss: both implementations were tested, and the wiring
    between one of them and a route was not.
  - **A test written against one platform's constant is a lock, not a guard — and it passes on the other
    platform precisely because the code is wrong.** `apiLauncher.cjs` consulted `process.platform` in its dev
    branch and hardcoded `SynapticLens.Api.exe` in its packaged one, so a packaged Linux app could never have
    started. Its test asserted that literal, and passed on every Linux runner *because* the branch ignored the
    platform: had the code been right, the test would have failed there. The tell is a test file that computes
    a platform-dependent value for some cases and writes it out for others — this one did exactly that, and the
    written-out case was the broken one. The fix is the same each time: make the platform a parameter so both
    branches are reachable from one machine.
  - **Sweeping for these is cheap, so do it when adding a platform rather than waiting for the failures.** The
    search that found the last of them:
    ```
    OperatingSystem.Is | RuntimeInformation.IsOSPlatform | process.platform | $IsWindows/$IsLinux
    '.exe' | LOCALAPPDATA | 'Cert:\' | win-x64 | win-unpacked | a path written with '\'
    ```
    A hit is fine where it is a **composition root** handing the value to a parameterised function — that is the
    shape `Program.cs`, `WorkerEngine.cs` and `main.cjs` all use. A hit is a finding where the branch decides
    behaviour and nothing can reach the other side. **And check for the rule stated twice**: `main.cjs` derived
    the config directory while the smoke fixture copied it, so the two could drift into the fixture isolating
    somewhere the app had stopped reading — a green suite testing the developer's real config. That is now one
    function, `electron/appPaths.cjs`.
  - **A per-OS seam makes this permanent, not one-off** — the same hole reopens for every implementation added
    behind it, so the guard is a job on that platform rather than more unit tests.
- **An advisory step that fails to *start* reports the same green as one that ran and found nothing.** Stryker
  refused to launch for over a month — `SynapticLens.Hl7.Core.Tests` references two projects, so it could not
  infer which to mutate — and because the step is `-Advisory` the refusal surfaced as a "finding" and the job
  passed. Nothing else noticed: the artifact upload logged `No files were found` as a warning, and a scheduled
  workflow nobody is obliged to read is where that goes to die. **When adding an advisory step, decide what
  distinguishes "ran and found nothing" from "never ran"** — an expected output file is usually the cheapest
  answer, and the upload warning was already the signal here, just not one anything acted on.
- **A test that rewrites a tracked file must stand down while `SYNAPTICLENS_GENERATED_DOCS_READONLY` is set.**
  The tests that keep a generated file current — `SupportedStandardsDocTests`, and the traceability matrix beside
  it — rewrite it whenever their output differs, and under Stryker a mutant is exactly what makes it differ. A
  catalogue string mutant left `docs/reference/supported-standards.md` with an empty message-type cell and every
  step green; the first commit made after that run would have shipped the mutant's output as documentation. CI is
  unaffected, since its checkout is thrown away, which is why the local run is the only place this can reach
  `main` from. `Invoke-Mutation` sets that variable around Stryker and then compares tracked files before and
  after, so a new test of the same shape fails the run rather than reaching a commit — but the *lockout* is still
  yours to honour when you write one, because the comparison only says that something wrote.
- **A mutant that will not compile takes its whole method's mutants with it, so a green run can be grading
  less than it says.** Stryker cannot attribute a CS0165 to one mutant and rolls the method back: four methods
  in `BaseStandardRules` were graded by nothing while the score read 91%. The two shapes that cause it — a
  pattern variable joined to its own use, and an `out` variable assigned inside a condition a mutant rewrites —
  are in `coding-guidelines.md`, and the ceiling in `Invoke-Mutation` is what notices a new one.
- **A `catch` that names a cause it did not verify turns a local bug into a phantom infrastructure problem.** A
  fallback message is written while thinking about one failure and then reports every failure as that one:
  "the API read failed" was true of a missing token scope and false of a JSON parse bug in the caller, and it
  cost a run to find out which. **Say what could not be established and point at the log; let the real error
  speak for itself.** The same reasoning as *when analysis stands down, say so* — a fallback must not sound more
  certain than the thing it replaced.
- **An explicit `permissions:` block sets every scope it does not name to `none`, so the call you did not think
  about returns 403.** Narrowing a token is right, and the cost is that the block is now an allow-list you have
  to complete: reading a workflow run's own jobs needs `actions: read`, which is easy to miss beside the
  `issues: write` the job was written for, and the failure is `Resource not accessible by integration` from a
  library call rather than anything naming the scope. **Enumerate the API calls a job makes, not the one it is
  for**, and prove it on a runner — no local gate can see a token scope.
- **`if: failure()` does not catch a job killed by `timeout-minutes` — that job concludes `cancelled`.** So does
  `!cancelled()`, which is false for it as well. A failure reporter written either way is green on exactly the
  run it exists for, and the only way to notice is to look at a scheduled run nobody looks at. The condition
  that works is `always() && needs.<job>.result != 'success'`; it costs a report when someone cancels a
  `workflow_dispatch` run by hand, which is the cheaper of the two mistakes. **Check the *conclusion* a failure
  mode actually produces before writing a condition against it** — `failure`, `cancelled`, `skipped` and
  `success` are four outcomes and the guard usually only imagines two.
- **A `timeout-minutes` measured on a developer machine is not a guard on a runner, and it fails as a
  cancellation rather than as a diagnosis.** A hosted Linux runner reports 2 processors against a workstation's
  24, so anything concurrency-bound is many times slower there; a guard sized from local runs kills the job
  mid-flight, and what the log shows is "the operation was canceled" rather than anything naming the real
  problem. **Size a timeout from what the work scales with on the runner — mutant count, file count — and
  generously**, never from a local run; the comment says what it guards against, not how long a run took.
  - **A job whose cost is registry-bound has no typical duration, so do not size a guard from one.** Anything
    dominated by `npm ci` or `npx --yes` is priced by conditions outside the repository: one `duplication` step
    ranged from seconds to minutes over a single unchanged commit in one day. Size the guard for the slowest run
    seen, not the median, and re-read a timeout as *the work did not fit* rather than as a finding — it cancels
    a step, so it names no check and no file.
  - **When a timeout has a tempting explanation, check it against the run that passed.** A lock-file change
    misses `actions/setup-node`'s cache, which makes a satisfying cause and was the wrong one here: the fastest
    run had the same lock and the same absent cache entry as the two that timed out. A plausible mechanism you
    have not falsified is a hypothesis, and writing it into a comment as the reason is how the next person
    inherits a phantom.
- **A workflow job's `name:` is its required-status-check context — renaming one silently blocks every pull
  request.** `main` requires several jobs by name, and **this file deliberately does not list them** — the copy
  that used to live here was wrong at every count it ever held (five, seven, eight, nine) because a job is added
  or renamed far more often than anyone thinks to update a doc. An entry whose instruction is "read the list"
  cannot also *be* the list.
  Branch protection matches on that string, so a job renamed for accuracy stops reporting under the old name, the
  requirement is never satisfied, and the pull request waits forever on a check that already passed under a new
  label. Nothing local catches it: the workflow is valid, the job runs, and the run is green. Read
  `gh api repos/{owner}/{repo}/branches/main/protection --jq '.required_status_checks.contexts'` before touching
  a `name:`, and update the protection rule in the same change — **merging or splitting a job is a rename too**,
  which is the form it takes when the motive is cost rather than wording.
- **A skipped job satisfies a required check, so "all green" and "never ran" look identical.** This is load
  bearing twice over and correct both times — the documentation-only filter and the Dependabot gate both rely on
  it — but it means a gate that skips too much reports success. When a filter is added or widened, check what it
  now skips against the required contexts, because that list is where the difference shows up and the pull
  request page is where it does not. **It is also why both scope jobs are required contexts themselves.** Every
  gated job declares `needs: changes`, so a *failing* `Evaluate CI Scope` or `Evaluate Smoke Test Scope` skips
  every job after it, and each skipped required context reads as satisfied: the pull request becomes mergeable
  having run nothing. Requiring the scope job turns its failure into a block — which is also what makes
  `ci.yml`'s Dependabot refusal step bite — so a required-context list rebuilt from "the gating jobs" that
  leaves out either scope job reopens the hole.
- **Treat a low coverage number as a question, not only as a finding.** It measures the renderer suite only:
  the smoke suite is invisible to it (another process, no v8 instrumentation) and mocked modules read as
  untested. Check what mocks the module and whether smoke drives it. The thresholds gate, but they are a floor
  under a **pessimistic** measure — so a file reading low is still a question about what exercises it, and
  raising the number by testing what is already covered by smoke is motion rather than progress.
- **Use `tree-kill` for a shell-spawned child, and await it.** `spawn(cmd, args, { shell: true })` makes the child
  `cmd.exe`, so `kill()` stops the shell and orphans the real process; `tree-kill` shells out to `taskkill`, so
  `shutdown(); process.exit()` exits before the kill happens. **Probe the port *and* enumerate the processes**
  (`Get-CimInstance Win32_Process`) — a supervisor logging "exited" is reporting its own bookkeeping, and a
  wedged tool with an empty output file looks identical to one still starting up.
- **Never run `check.ps1` twice at once.** *(Guarded: a second run takes an exclusive lock on `.check-lock`.)* Its
  reporting steps write **fixed paths in the repo root** and read their verdict back out of them, so two runs
  share those files — the benign outcome is a deadlock, the dangerous one a crossed verdict.
- **Match a guard's scope to the resource it protects, not to where the lock is convenient.** The `check.ps1`
  lock lives in the common git directory because InspectCode's cache is per *user*; a lock beside the script gave
  every worktree its own and silently stopped excluding anything.
- **Serializing a resource and removing the contention are different fixes, and the second is usually
  available.** A lock is right when the resource cannot be split; it is the wrong reflex when the contention
  exists only because two runs chose the same *name*.
- **A linter's `files:` glob is its scope — plant a violation in each tier you believe exists.** An unlinted file
  reports zero findings exactly like a clean one, and `npx eslint <unmatched-file>` is indistinguishable from a
  pass.
- **Confirm which signal a tool's verdict comes from.** A reporting tool may exit 0 with plenty to say —
  InspectCode exits 0 for findings, so judge it by the SARIF result count.
- **Plant a dead-code finding at the severity the gate reads.** The `deadcode` group runs InspectCode with
  `--severity=WARNING`, so it gates only that tier, and much of what looks dead is reported as a SUGGESTION —
  an uncalled non-private member (`UnusedMember.Global`) never trips it, and neither does removing the
  suppression of a rule whose last instance is gone. Measured on 2026-07-31: 338 findings at SUGGESTION, 0 at
  WARNING. So "dead code is gated at zero" means that tier, and a plant must itself report at WARNING (for
  instance by raising `MemberCanBePrivate.Global` in `SynapticLens.slnx.DotSettings` for the run) or it
  stays green and proves nothing.
- **A zero from the dead-code gate says nothing about a request field that nobody reads.** The unused-accessor
  inspection is off solution-wide and never-instantiated is off in `.editorconfig`, because System.Text.Json
  and model binding reach DTOs by reflection — so an option the API accepts, `openapi.json` documents and the
  handler ignores passes at zero. A knob that silently does nothing is worse than no knob: for each option a
  request carries, assert that two values give two behaviours, not merely that the field is accepted.
- **`@($x).Count` is 1 when `$x` is `$null`.** Table-test any count-the-results one-liner against empty / one /
  many / **key absent** — the last is realistic, since `results` is optional in SARIF.
- **Never let a tool inspect its own build output.** Generated artifacts are not source; findings about them are
  about code nobody wrote. Excluding it is only scoping where CI never held that output either — check, or the
  exclusion is hiding a finding rather than a distraction.
- **A tool config *replaces* the defaults unless it says otherwise.** gitleaks needs `[extend] useDefault = true`;
  without it the scan carries zero rules and reports a clean tree. Any config that narrows a gate has to be
  answered with a planted finding, because "found nothing" and "cannot find anything" print the same.
- **Plant on a path the tool does not already exclude by itself.** An exclusion test aimed at `node_modules`
  passes on gitleaks' own default allowlist whether or not your config was read — it proves nothing and looks
  green. Establish the control first: the same plant, with the exclusion removed, must be found.
- **Put prose *above* an `eslint-disable-next-line`, never between it and the code.** "Next line" is literal, so a
  directive above a multi-line comment lands on the comment's continuation. The tell is a pair of reports — an
  unused-directive warning plus the error it named.
- **ESLint flat config: later blocks win.** A scoped exception above a broader block that re-extends a preset is
  silently overridden. Verify an exception by re-running the measurement, not by reading the config.
- **Scope a text-matching gate to source, and reword the prose it flags.** Any grep-based ban hits the policy,
  the gate's own source, and comments explaining the rule. Do not build a comment-stripper.
- **Two runners in one package need two globs.** A default `**/*.spec.ts` collects the other's specs. Verify the
  file **count** after narrowing an include — it is a silent way to stop testing something.
- **A file whose bytes are all `\0` is corruption, not content.** Windows can leave size intact and data lost
  after an unclean shutdown, so it looks normal in a listing. Scanning only git-tracked files misses build output.
- **Assert the response when the response is the defect.** A UI-boundary test cannot see a request that never
  returns: the click fires the call and returns, the screen updates from a push event, and a hung response looks
  identical to an instant one. Use an `AbortSignal.timeout` so a hang names itself.
- **A client's "connected" callback is not the server's verdict.** Under TLS 1.3 the client certificate is sent
  *after* the server's Finished, so `tls.connect` resolves before the server has judged it. Assert what the peer
  actually gets — data, or a closed socket and nothing.
- **Assert invariants over a whole generated set, not samples of it.** Generated data's defects are *in the data*,
  invisible to every gate, and sampled tests happen to sample the clean rows. Validate a publisher's own artefact
  against your rules.
- **When you normalise a value, find every column compared against it.** Write counts into the importer's
  provenance file: they cost nothing, they diff, and they are the only thing between a re-import and a silent
  change of meaning.
- **Ask the page which source it was served.** The preview tool starts its dev server in the session's launch
  directory, not the worktree you moved to, so the app renders perfectly from the wrong build. One
  `fetch('/src/…')` of the module under test settles it.
- **Never let a dev server fall back to the next free port.** A fixed URL still resolves while a second process
  serves it — Electron loads another checkout's renderer against this one's backend and nothing looks wrong. Pass
  `--strictPort`, or ask the OS for a port rather than naming one.
- **A screen that renders is not evidence of which code produced it.**

## Refactoring

- **Re-measure duplication after extracting, not just that the code looks tidier.** Extracting a many-prop
  component relocates duplication into the callers' prop lists. If component duplication mirrors catalog
  duplication, fix the layer below.
- **When only the interface shape is left, stop extracting.** Two implementations of one contract always share
  `<inheritdoc/>`, signatures and delegating bodies; forcing that into a base class hides what distinguishes them.

## Docs & backlog

- **Ask whether this change made a doc wrong.** Removing a feature makes the design doc a liar; mark it
  "planned / not shipped" rather than deleting the thinking.
- **Comments state a constraint the code can't** — not what the next line does, and not why the change is
  correct.
- **Before writing a measurement down, ask what it is a property of — and never write down how long something
  took.** A figure describing the code, a protocol or a *method* holds until that changes, and is worth
  recording: the merged coverage report reading 65.3% against a naive sum's 44.4%, `TestResults` having
  accumulated 1,971 reports. An **execution time** describes one machine under one load on one day, so it is not
  recorded at all outside a dated ADR (`coding-guidelines.md` has the rule, and `docs:check` holds its clearest
  shapes). It decays *silently* — nothing re-measures it, and it keeps its authority in the meantime; the
  three merged scan groups' timings in `ci.yml` came in at a fraction of their written values a fortnight
  later, with the conclusion drawn from them still standing. The one that went furthest was
  `smoke.yml`'s "47% of runner spend from 9% of the jobs": the share held to within three points when it was
  finally re-taken, and the job count did not — smoke ran a third of the jobs, not a twelfth — so the half a
  reader would have reasoned from was the half that had rotted. **Dating it is what this repo already does
  and is not sufficient** — a date says the number is old, not whether the conclusion drawn from it still holds.
  Settle instead whether a reader will *reason from* the figure or only read why a past decision was taken. The
  second can be dated and left. The first has to be re-taken at the moment it is used, so **record how to
  measure it rather than the answer** — as the backlog item on the Windows smoke job now does, having found its
  own inherited figure unusable.
- **Nothing tracked may point a reader at `TODO.md`.** The backlog is GitHub Issues, and `TODO.md` is a retired
  local file that no clone contains, so a pointer to it is a dead end; link the issue, or state the fact where
  it is needed. **Gated** by check 4 of `check-doc-refs.mjs` (inside `docs:check`), which greps every
  tracked file rather than only the docs, because a dead pointer in a code comment is no better than one in
  prose. The exemptions are the files that state the rule, each carrying its reason in
  `app/scripts/lib/todo-refs.mjs`, and an exemption that stops matching fails too. It was gated only after
  `design.md` ended a receiver note with a pointer to the file, green the whole way.
