---
name: local-ci
description: >-
  Run SynapticLens's CI checks locally via scripts/check.ps1. Use this when asked to "run the checks", "run CI",
  "verify before committing", "is this ready to commit", or when finishing a change and needing to confirm every
  gate passes — and when a specific gate has failed and you need to know which group owns it. Also use it before
  proposing a commit, since a green run here is what CI will conclude. Do NOT restate or re-derive the check
  commands from the workflow files; the script is the source of truth and the workflows call it.
---

# Local CI

`scripts/check.ps1` is the source of truth for *what is checked*, exactly as `scripts/package.ps1` is for
packaging. The workflows call it, so a green run locally means what a green run in CI means.

```bash
pwsh -NoProfile -File scripts/check.ps1
```

**Never retype a check from a workflow file.** If a check isn't in the script, that is a bug in the script —
`app/scripts/check-workflow-parity.mjs` fails the build when a workflow runs something the script doesn't.

## Which group to reach for

The default run is `backend`, `frontend`, `docs`, `parity`, `duplication` and `deadcode` — the gating set, and
what a pull request is judged on. Dead code and duplication are **gated at zero**, so a finding there fails the
run.

<!-- gate-inventory:start -->

| symptom | group |
|---|---|
| Anything C#: build, tests, formatting, suppressions, stale `openapi.json` | `-Group backend` |
| Anything under `app/`: lint, prettier, i18n, typecheck, vitest, vite build | `-Group frontend` |
| A stale path in a doc, a rule tag, this table, a Codex skill adapter, a bare `npx` in a skill | `-Group docs` |
| "CI runs a check the script doesn't" | `-Group parity` |
| Copy-paste duplication (jscpd, `src` + `app/src`) | `-Group duplication` |
| Dead code (InspectCode over the solution, knip over `app/`) | `-Group deadcode` |
| The packaged app, the Electron shell, or a smoke flow | `-Group smoke` (packages first, the slowest group) |
| Credential in the working tree | `-Group secrets` (gitleaks must be installed) |
| Untrusted input reaching a file path, process or query (CodeQL, C# + JS/TS) | `-Group codeql` (the CodeQL CLI must be installed, or named by `CODEQL_CLI`) |
| Vulnerable/deprecated packages, npm audit | `-Include security` |
| Mutation score | `-Include mutation` (slow — minutes) |
| Everything | `-All` |

<!-- gate-inventory:end -->

This table must name every group `check.ps1` declares — `app/scripts/check-gate-inventory.mjs` fails `docs:check`
otherwise. It said `backend`, `frontend`, `parity` for a while after two more groups joined the default set.

**On a Mac, never run `-Group smoke` locally.** Each locally packaged app sets off a keychain password prompt,
and an unattended run stalls on it. Push and let the pull request's smoke jobs run, or dispatch `smoke.yml`.
`docs/reference/commands.md`, "Functional smoke test", has the command and the mechanism.

**One run at a time per repository, enforced** — a second exits 1 immediately rather than interleaving, and the
lock spans worktrees. **`-Group smoke` is exempt from that one and not from the checkout lock**: it runs
alongside a full `check.ps1` in *another* worktree, but not in the same checkout, where its packaging step's
`npm ci` removes `app/node_modules` out from under whatever else is running. Two smoke runs still serialise on
the certificate store, through their own short-lived mutex.

## Reading the result

The summary table ends with `pass`, `FAIL`, `findings` or `skipped`, and **the exit code is the verdict** —
non-zero when any *gating* step failed. `findings` is an advisory group reporting something without failing the
run.

Two things worth knowing when a run is red:

- **`openapi.json is up to date` failing usually means you changed an endpoint and have not committed the
  regenerated contract.** The build regenerates it; commit the result. This is deliberately identical to CI.
- **`schema.d.ts is up to date` is its frontend half, and fails for the same reason one step later** — the
  contract changed and the generated types were not regenerated. Run `npm run api:types` from `app/` and commit
  the result. Expect it to fail *with* the step above on a backend contract change: both are the same omission
  seen from two sides, so fix the contract first and this one usually follows.
- **The whole `security` group reports and none of it gates** — a vulnerability is published by someone else
  about code that has not changed. `npm audit` is split into shipped versus build tooling because that is the
  first triage question, not because one of them blocks; the build-time advisories that cannot be cleared are
  recorded in `docs/guidelines/coding-guidelines.md`, so do not try to make that half green.

## After a green run

Green here is necessary, not sufficient. Still re-read the diff against `docs/guidelines/code-review.md`, which
covers the traps that pass every gate and ship a bug anyway.
