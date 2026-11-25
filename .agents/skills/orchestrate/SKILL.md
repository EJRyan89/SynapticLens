---
name: orchestrate
description: >-
  How SynapticLens is worked on from several sessions at once: a hub checkout that stays on main and never gets
  edited, plus one git worktree per task (investigation, feature, bug fix). Use this when the user asks to start
  work in a worktree, to survey what the parallel sessions are doing, to merge a finished branch back, or to
  retire a worktree — and read it at the start of any session whose working directory is a worktree rather than
  the hub, because the obligations below are that session's, not the hub's. Do NOT use it for ordinary
  single-session work in the hub, or as a substitute for feature-workflow, which still governs how a feature is
  built once a worktree exists.
---

Read and follow `../../../.claude/skills/orchestrate/SKILL.md` as the authoritative workflow.
Resolve all relative paths and supporting resources from `../../../.claude/skills/orchestrate/`.
