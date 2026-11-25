---
name: local-ci
description: >-
  Run SynapticLens's CI checks locally via scripts/check.ps1. Use this when asked to "run the checks", "run CI",
  "verify before committing", "is this ready to commit", or when finishing a change and needing to confirm every
  gate passes — and when a specific gate has failed and you need to know which group owns it. Also use it before
  proposing a commit, since a green run here is what CI will conclude. Do NOT restate or re-derive the check
  commands from the workflow files; the script is the source of truth and the workflows call it.
---

Read and follow `../../../.claude/skills/local-ci/SKILL.md` as the authoritative workflow.
Resolve all relative paths and supporting resources from `../../../.claude/skills/local-ci/`.
