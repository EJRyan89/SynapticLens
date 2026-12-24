# Decision records

Dated records of decisions that were **contested, revisited, or driven by a measurement**. One file each,
`NNNN-slug.md`, numbered from 0001 in the order they are taken.

## What these are for

**A record exists so the next contributor does not re-propose an option that was already weighed and
rejected.** It is read by people and by coding agents picking the work up cold, so write it to be *grepped*:
name the tool, the flag, the number. It is not meant to be read end to end.

**A record is not where something an outside reader relies on lives.** A position on a published standard that
a device vendor might dispute is a ruling, and goes in `../reference/conformance-rulings.md`; the basis for
redistributing bundled data a rights holder might ask about goes in `../reference/licence-basis.md`. Those are
kept current as the facts move, where a record is dated and never revised.

**Nothing executes a record.** A record is cited — from Markdown, a code comment, a `.csproj` or a script — for
reasoning the citing file chooses not to repeat, and nothing else depends on it.

## What belongs here rather than elsewhere

| It is | Where it goes |
|---|---|
| A dated decision, with the numbers that drove it | **here** |
| How to use a piece of code, or a hazard an editor could trip | a code comment, present tense, no dates |
| How an external standard is met | `../reference/spec-conformance.md`, and `///` on the member |
| A reading taken where a publisher's documents contradict each other | `../reference/conformance-rulings.md` |
| What the system *is* now | `../reference/design.md` |
| Work intended but not done | a GitHub issue — `../../CONTRIBUTING.md` §8 |

A measurement is the clearest signal a thing belongs here: it has a date, it can only be verified by re-running
it, and in a code comment it silently reads as current fact long after it stops being one. A dated measurement
in a comment is the commonest wrong claim a comment carries.

## Format

Keep it short. `Status` and `Supersedes` are the parts a code comment could never carry, and the reason this
directory exists at all.

```markdown
# 7. Short imperative title

Date: 2026-08-23
Status: Accepted | Superseded by ADR-0009 | Reversed
Supersedes: ADR-0004   (omit when none)

## Context
What forced a choice. Include the measurement.

## Decision
What was chosen.

## Consequences
What this now constrains, and which options it closes.
```

**Never edit a superseded record's substance.** Change its `Status` line to point at the one that replaced it
and leave the rest, including anything it got wrong — a record that is quietly corrected cannot show that the
reasoning moved, which is the whole value here.

## Index

| # | Decision | Status |
|---|---|---|
| [0001](0001-size-the-monthly-mutation-guard-from-the-public-runner.md) | Size the monthly mutation guard from the public runner | Accepted |
