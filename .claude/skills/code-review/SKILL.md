---
name: code-review
description: >-
  Review a SynapticLens change — the current branch against main, a pull request number, or a path — for
  correctness bugs, the repository's documented traps and conventions, and the invariants no gate enforces
  (both parity pairs, spec-conformance kept in step, tests for touched code, where a fact is written down). Use
  it when asked to "review this", "code review", "review the PR", "check this diff", or to re-read a change
  before calling it done. It is the whole review for this repository and takes over /code-review by sharing
  its name; the bundled alias /review still runs the generic skill, so do not use that here. Do NOT use it to
  run the gates — local-ci does that — and do NOT edit code during the review unless the user asks for the
  findings to be applied.
---

# Reviewing a change

The gates already fail on formatting, analyzers, suppressions, missing translations, dead code, duplication and
contract drift. **A review here is for what passes every gate and still ships a bug**, and this repository has
written most of that down. A generic review does not read those documents, so it misses the traps they record
and spends its findings on what a gate already refuses. This procedure reads them first.

## 1. Settle the target and read the whole change

| Asked for | Diff |
|---|---|
| Nothing | `git diff main...HEAD` plus `git diff HEAD` — the branch *and* its uncommitted work |
| A pull request number | `gh pr diff <n>` and `gh pr view <n>` for the stated intent |
| A path or a branch | that path against `main`, or `git diff main...<branch>` |

**This skill shares its name with the bundled `code-review` so that `/code-review` runs it, and takes none of
that skill's arguments** — no effort level, `--comment` or `ultra`. An effort level is ignored; the review is
always the one below. `--fix` means the same as asking for the findings to be applied.

Read every changed file in full where the hunk alone cannot show what it touches — a caller, the other half of a
pair, the test that should have moved with it. **A review of hunks reviews the lines that changed and not the
code they changed.** If the working directory is the hub and the change lives in a worktree, read it from that
worktree's path rather than the hub's copy.

## 2. Map the change to areas, and load only those rules

The two rule documents are about 1,600 lines together; load the sections the diff reaches, by heading, and
say which ones were read.

| The diff touches | Read in [`code-review.md`](../../../docs/guidelines/code-review.md) | Read in [`coding-guidelines.md`](../../../docs/guidelines/coding-guidelines.md) | And |
|---|---|---|---|
| Anything | Correctness; Docs & backlog | Comments; Bypasses; Compatibility | the root `CLAUDE.md` |
| `src/`, C# anywhere | Tests; Migrations & removals; Refactoring | C# style; Member layout; XML documentation; Tests; Duplication | [`src/CLAUDE.md`](../../../src/CLAUDE.md) |
| HL7 rules, profiles, generation, `standards/` | Tests | HL7 correctness | [`spec-conformance.md`](../../../docs/reference/spec-conformance.md) — the sections the change reaches |
| An endpoint or its request/response types | Dev vs. production | The REST surface is a contract | |
| `app/src/` | Frontend; Tests; Dev vs. production; Migrations & removals | Frontend; Tests; Duplication | [`app/src/CLAUDE.md`](../../../app/src/CLAUDE.md) |
| `app/electron/` | Frontend; Dev vs. production | Frontend | [`app/electron/CLAUDE.md`](../../../app/electron/CLAUDE.md) |
| `scripts/`, `app/scripts/`, `.github/`, `app/smoke/` | Checks & tooling | Environment | [`commands.md`](../../../docs/reference/commands.md) for the command touched |
| A package reference or `package.json` dependency | | Dependencies & licensing | |
| Prose — `docs/`, a `CLAUDE.md`, a skill | Docs & backlog | | the `docs-change` skill's sections 2 and 3 |
| A proposal to change how something is done | | | [`rejected.md`](../../../docs/reference/rejected.md), always |

**Skip every rule tagged [gated].** A violation fails the build, so reporting it is noise; the [convention]
rules and the traps in `code-review.md` are what this review exists for. The exception is a change that *edits
a gate itself* — then whether the gate still catches what it claims is the review.

## 3. Look for these, in this order

1. **Bugs.** Wrong result, crash, leak, race, a lifecycle that can start twice or be replaced while running, a
   failure reported as an empty answer, a status that claims more than happened. Hold each suspicion against
   the matching trap in `code-review.md` — most classes of bug this code produces are already described there,
   with the oracle that exposes them.
2. **What no gate enforces.**
   - **Parity.** A change to one side of Simulator ⇄ Receiver or Generator ⇄ Validator that is not
     direction-specific must be evaluated against the other side. Open the other side and check; a finding
     names what the other side does now.
   - **Promises.** Validation rules, ACK semantics, framing, timing or generation changed without the same
     change to `spec-conformance.md` — or a compliance claim held by a comment rather than a test.
   - **Tests.** Code touched without tests where it had none; a test that cannot fail — a constant asserted
     against itself, a silence the fixture never reaches, an assertion that passes on an empty collection.
   - **Placement.** A fact written in the wrong home — history in `design.md`, a trap beside the design it bit,
     a dated decision outside `docs/adr/` — or a re-proposal of a row in `rejected.md`.
3. **Conventions.** The [convention] rules from the sections loaded in step 2.
4. **Reuse and simplification.** A second implementation of something `shared/`, `shared/ui`, `Core` or
   `Hl7.Core` already provides; a column or control written twice rather than through the shared factory. The
   duplication gate sees only literal clones, so a parallel implementation in different words passes it.

## 4. Verify before reporting

**"Should be" is not a finding.** For each candidate:

- Establish the failure concretely — the input or interleaving, and the wrong outcome. Run the narrowest test,
  grep the artifact, or read the caller; do not run the full gate set for a review.
- Drop it if a gate would already fail on it, and say which gate in one line at the end rather than as a finding.
- Drop it if it only restates the diff's own intent, or objects to something `rejected.md` or `design.md` has
  already settled — unless the change contradicts that settlement, which *is* a finding.
- Mark what remains **confirmed** (reproduced or unambiguous from the code) or **plausible** (a real path, not
  exercised).

## 5. Report

Rank by severity. For each finding give the file and line, one sentence stating the defect, the concrete
failure, and **the rule it breaks — document and heading — or "no written rule"**. A finding with no written
rule behind it is not weaker for that; it is a candidate trap for `code-review.md`, so say so.

When the runtime provides a structured findings tool, report through it; otherwise a ranked list. Finish with
the sections read, the gated issues skipped, and anything the review could not check — a behaviour only the
packaged app or a live socket shows, say.

**Do not write the new trap into `code-review.md` from inside a review.** Propose the entry; adding it is a
docs change of its own, and from a worktree session it goes to Ed with the report.

## Applying findings

Only when asked. Apply the confirmed findings, add the failing test first for any bug fix, then run the groups
the change reaches through the `local-ci` skill and re-report each finding as fixed, skipped or needing no
change.
