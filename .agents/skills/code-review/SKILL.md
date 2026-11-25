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

Read and follow `../../../.claude/skills/code-review/SKILL.md` as the authoritative workflow.
Resolve all relative paths and supporting resources from `../../../.claude/skills/code-review/`.
