# 1. Size the monthly mutation guard from the public runner

Date: 2026-12-23
Status: Accepted

## Context

`mutation.yml` runs Stryker.NET over `Hl7.Core` once a month and enforces the codebase floor. Its job guard is
`timeout-minutes: 120`, sized from one `workflow_dispatch` run on 2026-09-04: 1486 mutants tested in about 74
minutes on a 2-processor `ubuntu-latest` runner, at concurrency 2. That is about 3.0 seconds of wall time per
tested mutant.

The scheduled runs on 2026-10-01, 2026-11-01 and 2026-12-02 were all cancelled at that guard, so the floor went
three months unenforced. The 2026-12-02 run had **1973** mutants to test, 33% more than September, and still ran
on 2 processors.

The repository has been public since 2026-12-22, and GitHub's standard Linux runner for a public repository has
4 processors where a private one has 2. A `workflow_dispatch` run on 2026-12-23
([run 51430450843](https://github.com/EJRyan89/SynapticLens/actions/runs/51430450843)), with the guard
temporarily raised to 350 so it could not be cut short, measured:

| | 2026-09-04 (private) | 2026-12-23 (public) |
|---|---|---|
| Processors / Stryker concurrency | 2 / 2 | 4 / 4 |
| Mutants created / tested | 2261 / 1486 | 2656 / 1973 |
| Testing phase | about 74 minutes (whole run) | 51m58s |
| Stryker total (`Time Elapsed`) | — | 53m32s |
| Job, checkout to report | — | 54m08s |
| Wall time per tested mutant | about 3.0 s | about 1.6 s |
| Score / timeouts | 78.74 / 10 | 87.33 / 12 |

The run reached its verdict and enforced the floor of 70. It failed afterwards on the separate uncompilable-mutant
ceiling, 263 against 226, which is an independent finding about the code and not about the budget.

## Decision

**Keep `timeout-minutes: 120` and let the runner supply the speed.** `check.ps1` already sets Stryker's
concurrency to `min(ProcessorCount, 12)`, so the run picks up all 4 processors with no change. A 120-minute guard
is about 2.2 times the measured job, which restores more slack than the 1.6 times the September sizing had.

The other levers were weighed against this measurement and not taken:

- **Sharding across a matrix.** It produces one score per shard and no whole-codebase number, which is the only
  thing the floor can gate on (`design.md`, "The monthly run's budget is sized from the runner").
- **Excluding mutants or lowering the mutation level.** Both were already measured and rejected for what stops
  being tested (`rejected.md`), and the run now fits without them.
- **Narrowing the test projects.** The three suites are the measured set. Conformance alone moves the score by
  more than 25 points.
- **Raising the guard toward 360.** That treats the symptom. At 120 the run already has more than twice its
  measured length.

## Consequences

- **The budget depends on the repository staying public.** On a 2-processor runner the same mutant set comes to
  roughly 100 minutes at September's rate, which is inside 120 with almost no slack. A move back to private
  hosting reopens this decision.
- At the measured rate, 120 minutes covers roughly 4000 tested mutants after the fixed build-and-analysis cost.
  That is about double today's count, so mutant growth is the quantity to watch, not the calendar.
- Tighten the guard only against several readings from this runner, never against this one.
