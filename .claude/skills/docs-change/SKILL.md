---
name: docs-change
description: >-
  Change SynapticLens's tracked documentation — CLAUDE.md and its nested branches, docs/reference/,
  docs/guidelines/, CONTRIBUTING.md, README.md, the ADRs. Use when the task is writing or correcting prose
  rather than code: recording a design, correcting a claim that no longer holds, moving a section between
  documents, or adding a rejected alternative. It settles which file owns the fact, holds the writing to the
  present-tense rule, and verifies with the docs group rather than the full gate set. Do NOT use it for a
  feature's own documentation, which feature-workflow already covers in the same change as the code, and do NOT
  use it to write a code comment.
---

# Changing the documentation

Prose here is held to the same standard as code, and the failure mode is different: a wrong document is not
red, it is confidently wrong for as long as nobody re-reads it. This is the procedure that makes a change to it
verifiable.

## 1. Before proposing anything, check it is not already settled

**Read [`docs/reference/rejected.md`](../../../docs/reference/rejected.md).** It lists alternatives someone
could still reasonably choose and the reason each stays rejected. Re-proposing a settled question is the most
expensive mistake available here, and the index exists because the rejections are unfindable otherwise —
`considered and rejected`, `considered and dropped`, `is the wrong route` and `measured and rejected` are all
real phrasings in one document.

If the change *is* a rejection, add a row: what was rejected, why in one line, the document that argues it, and
a phrase quoted from that argument. The gate fails when the quote stops appearing, which is how the index
survives its sources being rewritten.

## 2. Settle which file owns the fact

`CLAUDE.md`'s "Where everything else lives" table is the answer and is not repeated here — read it. The
distinctions that get missed:

- **`design.md` is not a decision log.** It states the shape the system has now and the constraint behind each
  part. A dated decision goes in `docs/adr/`. A *measurement* keeps its date and belongs here: a figure whose
  age cannot be seen is worse than no figure. **An execution time is the exception — it is not written down
  anywhere but an ADR.** State the decision a timing supported, not the timing; `coding-guidelines.md` has the
  rule and what still counts as a configured duration.
- **A trap a bug taught goes in `code-review.md`**, not beside the design it bit.
- **A promise about externally-defined behaviour goes in `spec-conformance.md`**, in the same change as the
  code, always.
- **The root keeps what fails *silently* when nobody reads it**, and that is the test rather than size. A branch
  and a `docs/` pointer both cost a session nothing until it opens them — but Claude Code opens a branch by
  itself and opens neither `docs/` nor a link. So the architecture map and both parity rules stay at the root: a
  parity pair drifting is the one failure no gate catches, and a pointer nobody follows reads exactly like
  getting it right. Anything **gated** becomes a pointer, because being wrong about it is loud. Anything
  **tree-shaped** goes to that tree, where it still loads automatically for the sessions it concerns.
- A nested file must be named in the root's directory-guidance table or `docs:check` fails: Claude Code loads
  one automatically and Codex never does, so an unlisted one is guidance half the tooling reads.

## 3. Write it in the present tense

- **State the constraint, never the repair.** No "no longer", no "used to", no "this replaces". `git log` has
  the sequence and an ADR has the decision.
- **Write the alternative, not the episode.** *"A job-level `if:` is the cheaper shape and is wrong, because a
  skipped required check satisfies branch protection"* carries everything *"it began as a job-level `if:` and we
  changed it"* does, and stays true after the next change.
- **Two rows where the second deprecates the first are one row.**
- **A passage needing three thousand characters is an ADR wearing a table row.** Write it in `docs/adr/` and
  leave a sentence pointing at it.
- **Emphasis is `*italic*`** — the repository writes it that way roughly 470 times against 2 of the underscore
  form, and Prettier is deliberately kept off these files so the two halves of one document set agree.

## 4. Correct the runtime wording too

When a change makes a claim more precise, grep for the claim's **user-facing** phrasing — an error message,
`--help` text, a gate's failure output. That copy is read at the moment somebody is deciding what to do and is
the least likely to be reviewed, because a reviewer reads the code around it. A claim in `check.ps1`'s lock
message stayed wrong while the comment eight lines above it was right.

## 5. Verify

A document carries no review date: `git log` has when it last changed, and `docs:check` refuses the line.

```sh
pwsh -NoProfile -File scripts/check.ps1 -Group docs   # the whole verification for a prose-only change
npm run docs:measure                                  # what the change did to the set's figures
```

`-Group docs` is the full gate for documentation: link resolution, the rule inventory, the check inventory, the
Codex configuration and branch table, and the rejected index. **A documentation-only pull request runs that
group and nothing else**, so it is genuinely what CI will conclude — with two exceptions that are not
documentation-only however they are spelled: Markdown under `app/` other than a `CLAUDE.md`, which Prettier
formats, and `conformance-traceability.md`, which the conformance suite regenerates. Touch either and run the
full set.

`docs:measure` reports and never fails. Read it for the two figures with a target: `CLAUDE.md` against Codex's
32 KiB default, and the count of phrases narrating a document's own past.

## 6. When `CLAUDE.md` will not fit

The ceiling is Codex's own default, not the number in `.codex/config.toml`, and `check-ai-config.mjs` fails
both when the file exceeds the limit and when the limit exceeds that default. **Raising it is not an option** —
it works only for a Codex that loaded the config, and one that did not reads a truncated document. Make room by
moving a section into a nested `CLAUDE.md` and naming it in the root's table.

## 7. Do not restate what a gate already states

`CONTRIBUTING.md` §6 carries the one list of which checks gate, and `check-gate-inventory.mjs` reads that list
back out of `check.ps1`. Do not repeat a group list anywhere else: a document that only *mentions* a group is
held to the group being real, and nothing more.
