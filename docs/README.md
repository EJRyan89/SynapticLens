# SynapticLens documentation

Three kinds of docs, split by how binding they are:

## `guidelines/` — advisory (how we work)

How to write code and review it. Practices and conventions; some are build-gated, all are here to be followed.

| Doc | What it covers |
|---|---|
| [coding-guidelines.md](guidelines/coding-guidelines.md) | **The single source of truth for how we write code.** C# style, `#region` layout, XML docs, the no-suppression rule, tests, frontend (TS/i18n/Tailwind), dependencies & licensing, HL7 correctness, the REST contract. `CLAUDE.md` and `CONTRIBUTING.md` summarize and link here. |
| [code-review.md](guidelines/code-review.md) | The review checklist — the traps that pass every gate and still ship a bug. Each entry cites the incident that earned it. |

## `reference/` — formal (what exists and why)

The design of the system and the externally-defined contracts it implements. Descriptive, not advisory.

| Doc | What it covers |
|---|---|
| [design.md](reference/design.md) | Architecture, rationale, data flow, data models, per-domain design, and a Terms glossary. |
| [rejected.md](reference/rejected.md) | **Alternatives already rejected, with a pointer to the argument.** Read before proposing a change to how the tooling or the documents work; each row quotes its source and `docs:check` fails when the quote stops matching. |
| [spec-conformance.md](reference/spec-conformance.md) | The externally-defined HL7 behavior: parsing, validation rules, ACK semantics, transport framing, timing, generation. The contract the conformance suite proves. |
| [conformance-rulings.md](reference/conformance-rulings.md) | **Where a publisher's documents contradict each other, the reading the validator takes** and the counted evidence for it — what a vendor disputing a verdict needs to see. |
| [licence-basis.md](reference/licence-basis.md) | Why bundled third-party data that carries no grant of its own is redistributed, and what would reverse it — what a rights holder asking needs to see. |
| [conformance-traceability.md](reference/conformance-traceability.md) | **Generated** — every requirement paired with the test that proves it. Produced from the catalogue in `tests/SynapticLens.Conformance.Tests` and drift-gated; never hand-edit. |
| [supported-standards.md](reference/supported-standards.md) | **Generated** — the HL7 editions, IHE profiles and content modules this build validates against, and which of them it can generate for. Produced from the catalogues by `tests/SynapticLens.Hl7.Core.Tests` and drift-gated; never hand-edit. |

## `adr/` — dated decisions

| Doc | What it covers |
|---|---|
| [adr/README.md](adr/README.md) | Decisions that were contested, revisited, or driven by a measurement — one dated file each, with `Status` and `Supersedes`, never revised after the fact. **Nothing executes a record**: it is cited for reasoning the citing file does not repeat. A measurement in a code comment belongs here instead. |

## Related, at the repo root

- [`README.md`](../README.md) — build & run quickstart.
- [`CONTRIBUTING.md`](../CONTRIBUTING.md) — onboarding: setup, running, the code map, the commit gates.
- [`CLAUDE.md`](../CLAUDE.md) — canonical agent guidance: the architecture map, both parity pairs, commands and a terse
  conventions summary, auto-loaded by Claude Code and Codex. Tree-specific guidance lives in a nested `CLAUDE.md`
  the root names — [`src/CLAUDE.md`](../src/CLAUDE.md), [`app/src/CLAUDE.md`](../app/src/CLAUDE.md),
  [`app/electron/CLAUDE.md`](../app/electron/CLAUDE.md).

## Keeping docs true

`reference/` docs describe the code; when they drift, they mislead. Two things guard against it:

- **Generated where possible.** `openapi.json` (the REST contract), `conformance-traceability.md` (the
  requirement↔test matrix) and `supported-standards.md` (what the build validates and generates against) are
  generated on every build and CI-drift-gated — they cannot go stale silently. Prefer pointing at a generated
  artifact over hand-maintaining a parallel list.
- **`npm run docs:check`** (gated in CI) holds the mechanical drift classes a hand review misses — a cited path
  or relative link that does not resolve, a rule the build enforces that `coding-guidelines.md` does not document
  or the reverse, a check table that disagrees with `scripts/check.ps1`. The `docs` row of `CONTRIBUTING.md` §6 is
  the one list of what it checks, and `app/package.json` is what runs.

**No document carries a review date.** `git log` already holds when a file last changed, and a hand-written
*Last reviewed* line is no better evidence that a document was reconciled against the code than that commit is.
What such a line does instead is grow into a changelog of the document, which the present-tense rule forbids, and
conflict between any two changes to the same file, since every one of them rewrites it. `check-doc-refs.mjs`
fails on one.
