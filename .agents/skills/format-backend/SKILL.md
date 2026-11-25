---
name: format-backend
description: >-
  Format the C# files changed on the current branch — dotnet format whitespace + style (IDE*) against the
  solution — and offer to apply the fixes. Use when the user asks to "format the backend", "fix the formatting",
  "run dotnet format", or when a build has failed on IDE0055 / IDE0011 / IDE0090 or another style rule whose fix
  is mechanical. Scoped to the diff, so it costs a restore plus a formatter pass rather than the full gate set.
  Do NOT use it as a substitute for the backend group of scripts/check.ps1, which builds and tests as well, and
  do NOT use it on frontend files — format-frontend covers those.
---

Read and follow `../../../.claude/skills/format-backend/SKILL.md` as the authoritative workflow.
Resolve all relative paths and supporting resources from `../../../.claude/skills/format-backend/`.
