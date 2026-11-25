---
name: feature-workflow
description: >-
  The standard plan-first procedure for building a non-trivial SynapticLens feature, enhancement, bug fix, or
  refactor. Use it when the user asks to build, implement, add, wire up, or tackle feature-sized work. It creates
  a dedicated worktree, plans with the strongest suitable model, gets user approval, implements test-first,
  updates design and behavioral documentation, verifies every gate, then integrates and retires the worktree.
  Do NOT edit product code for a feature before running this. Do NOT use it for dependency bumps, code reviews,
  questions about existing code, or trivial one-line chores.
---

# Feature workflow

The point of this procedure is a slower, higher-confidence cadence: every feature lands **shippable** (all gates
green, could be packaged) **and fully documented** (design + behavioral docs match the code that shipped, in the
same change). It formalizes what `CLAUDE.md` already asks for — keep `docs/reference/spec-conformance.md` in sync
in the same change; re-read a diff against `docs/guidelines/code-review.md` before calling it done — and adds an explicit plan-first,
model-recommendation, test-first loop. Documentation debt is the thing this exists to prevent, so the doc step is
not optional garnish; it is part of "done."

Work the loop in order. Don't skip ahead to code.

## 1. Take the work into a worktree

The feature gets a worktree and a branch of its own; the hub checkout stays on `main` and is never edited, so it
can still answer questions about everything else while this is in flight. Create it before the first edit:

```sh
npm run worktree -- feat/<name>
```

That creates `.claude/worktrees/feat-<name>` in the hub on branch `feat/<name>` from `main`, and refuses while the
hub does not ignore `.claude/worktrees/`. Then move the active agent session into it using the runtime's native
worktree or workspace transition. In Claude Code, use `EnterWorktree` with the printed path as `path:`, never
`name:`, which creates a *different* worktree on a `worktree-<name>` branch. The `orchestrate` skill is
authoritative for the layout, the hub guard, the two resources that stay serialized across trees, and the merge
protocol this loop ends on; read it rather than re-deriving any of that here.

Three things bite at exactly this step:

- **Do it before planning, not after.** The plans directory is keyed by working directory, the same as memory is,
  so a session that plans in the hub and enters a worktree afterwards leaves its plan behind.
- **Plan mode cannot create the worktree** — `npm run worktree` is a write. If the session is already in plan
  mode when this skill fires, say so, plan where you are, and make the worktree the first act of step 5. That is
  the worse order, per the point above; prefer getting in first.
- **Path-scoped project memory may not follow the session.** If the active runtime keys memory by absolute path,
  load the hub's project memory explicitly and say that you did. Tracked instructions and skills travel with the
  worktree; runtime-managed memory may not.

## 2. Start in plan mode with the strongest planning model

Planning is where the leverage is, so use the runtime's read-only planning mode and strongest suitable reasoning
model. In Claude Code that means Plan mode on Opus; in another runtime use its closest equivalents. If the
current runtime or session cannot switch mode or model itself, state the expectation and ask the user to switch
before implementation. Do not proceed into implementation prematurely.

## 3. Intake

Get the concrete starting context from the user: a GitHub issue — the backlog is issues, `CONTRIBUTING.md` §8 —
or a described need. **An open issue is not the start signal; the user giving you one is.** Restate what you
understand the feature to be and its boundaries before exploring — a wrong framing here costs the most.

## 4. Plan

Explore the codebase, design the approach, and write the plan to the plan file. Reuse existing patterns and
utilities rather than inventing parallel ones (this repo has strong conventions — `shared/ui` primitives, the
transport abstraction, the conformance suite, `TransportConfigForm`, etc.). Surface genuine forks to the user
rather than guessing.

**End every plan with a one-line implementation-model recommendation**, so the user can choose the cheapest
model that will still do the job well:

- Recommend a **balanced implementation model** (Claude Sonnet or the runtime equivalent) when the plan is
  concrete and unambiguous, the changes are localized or follow an established pattern, and no subtle standards,
  performance, security, or concurrency judgement remains during implementation.
- Recommend the **strongest reasoning model** (Claude Opus or the runtime equivalent) when open design judgement
  remains, the change is cross-cutting or architectural, or it touches HL7/IHE standards conformance,
  timing/concurrency, or a performance-sensitive path.

Give the rationale in a sentence. **The user has the final say on the model** and approves it together with the
plan. If they choose a less capable implementation model, tighten the plan until execution is unambiguous.

## 5. Implement (after the plan and model are approved)

**Test-driven where practical: write the failing test first**, then make it pass. This matters most for anything
behavioral or standards-related — it mirrors the existing conformance discipline (a rule that can't fail is not a
rule). Honor the standing rules already in force:

- Touching an uncovered area means adding tests as part of the change.
- Any standards/requirements-compliance change **must** be enforced by a conformance test (see
  `tests/SynapticLens.Conformance.Tests`), never asserted by a comment.
- Prefer established libraries over bespoke implementations where one fits.
- Follow `CLAUDE.md` conventions (C# style + regions, no in-source suppressions, i18n for user-facing text,
  semantic Tailwind tokens, reuse `shared/ui`). The build gates most of these; don't fight them with suppressions.

## 6. Verify — the full gate set

Run everything, green before proceeding. Commands live in `CLAUDE.md`; in short:

- Backend: `dotnet build SynapticLens.slnx` (0 warnings / 0 errors — warnings are errors) then
  `dotnet test SynapticLens.slnx`.
- Frontend (`app/`): `prettier`, `npm run typecheck`, `npm run lint`, `npm run i18n:check`, `npm test`,
  `npm run build`.
- If the API surface changed, rebuild the Api (regenerates `openapi.json`) and run `npm run api:types`; commit
  the regenerated contract. If the conformance catalogue changed, let the drift gate regenerate
  `docs/reference/conformance-traceability.md`.
- **Re-read the diff against `docs/guidelines/code-review.md`** — the traps that pass every gate and still ship a bug. Green
  gates are necessary, not sufficient. If a bug slips a gate, add the trap there.

## 7. Document to match what actually shipped — in the same change

Update documentation to the *finalized* implementation (not the plan — they can diverge). Which file owns
which fact, and how the prose is held to the present tense, is the `docs-change` skill — read it rather
than deciding afresh, but keep the edits in *this* change rather than splitting them out:

- **Design doc** (`docs/reference/design.md`) — architecture, rationale, data flow, any new project/surface.
- **Behavioral spec** (`docs/reference/spec-conformance.md`) — validation rules, ACK semantics, framing, timing,
  generation: the externally-defined contract. Keep it truthful to the code.
- **Conformance matrix** (`docs/reference/conformance-traceability.md`) — generated; ensure it regenerated if
  requirements changed.
- **Guidance** (`CLAUDE.md` + `docs/guidelines/coding-guidelines.md`) — update if a convention or gotcha changed.
- **Backlog** — *if* the work came from an issue, the pull request says `Closes #N`, so the merge closes it.
  That makes the merge the deadline for the *why*: put it in a **tracked** doc (`docs/reference/design.md` for a
  design decision, `docs/guidelines/code-review.md` for a trap a bug taught) in this change — never *only* in the
  commit message, the pull request description or a closing comment on the issue. A closed issue is searchable,
  but nobody reading the code is searching it, and all three are deleted when the project moves to its public
  repository (`docs/reference/going-public.md`). Check the why actually landed somewhere tracked *before* the merge; that
  check is the whole discipline. Skip this bullet when the work came from no issue.
  **Put `Closes #N` in the pull request when it is opened**, not after — it is the step most often forgotten,
  because closing the item and writing the docs happen at the same moment and the docs feel like the job.
- **`npm run docs:check`** must stay green — repo paths and relative links resolve, and the analyzer rules the
  build enforces match the ones `coding-guidelines.md` documents (change a rule's severity, update the doc).

## 8. Definition of done

A feature is done only when **all five** hold, in the one change:

- [ ] Every gate is green (build 0/0, all tests, frontend checks, contract regenerated if touched).
- [ ] Behavior verified end-to-end (not just unit tests) and re-read against `docs/guidelines/code-review.md`.
- [ ] Design + behavioral + supporting docs updated to match the shipped code; the originating issue
      named with `Closes #N` if there was one; `npm run docs:check` green.
- [ ] Nothing left running or lying around: no backgrounded command still alive from this change, no throwaway
      probe or scratch project left behind. Unlike the three above, nothing reports this one — a superseded
      background job is invisible until someone happens to look, and one ran for **six hours** (21,905 CPU
      seconds) before it was spotted. Identify a process before deciding it is not yours:
      `Get-CimInstance Win32_Process -Filter "Name='node.exe'" | Select ProcessId,CreationDate,CommandLine`.
- [ ] The branch is fast-forward merged from the hub and the worktree retired in the same breath. Like the bullet
      above, nothing reports this one: a finished worktree left on disk reads as an active one on the next
      survey, and the branch it holds is work nobody can see from `main`. `orchestrate` has the commands. If the
      merge refuses to fast-forward, the branch is stale — rebase from *inside* the worktree, never from the hub,
      whose view of this tree's working state is a guess.

"Shippable" means it passes all gates and could be packaged. "The same change" means one coherent,
fully-verified, fully-documented unit of work — a single pull request, whose checks passed on a branch up to
date with `main`.

Meeting all five is also what makes the session safe to end: the tree is committed, the commit carries the
*why*, and anything unfinished is in the backlog rather than in the conversation. That is the state where a
starting a fresh session — or a context compaction — costs nothing, which is why this list is the breakpoint
check as well as the done check.
