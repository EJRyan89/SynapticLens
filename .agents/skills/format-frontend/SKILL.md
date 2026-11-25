---
name: format-frontend
description: >-
  Format and lint-fix the frontend files changed on the current branch — Prettier for layout, then ESLint --fix —
  across everything under app/. Use when the user asks to "format the frontend", "run prettier", "fix the lint
  errors", or when npm run lint or npm run format:check has failed and the fix is mechanical. Scoped to the diff,
  so it is fast enough to run before a commit. Do NOT use it as a substitute for the frontend group of
  scripts/check.ps1, which typechecks, tests and builds as well, and do NOT use it on C# files — format-backend
  covers those.
---

Read and follow `../../../.claude/skills/format-frontend/SKILL.md` as the authoritative workflow.
Resolve all relative paths and supporting resources from `../../../.claude/skills/format-frontend/`.
