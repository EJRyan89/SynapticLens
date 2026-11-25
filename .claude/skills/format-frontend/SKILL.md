---
name: format-frontend
description: >-
  Format and lint-fix the frontend files changed on the current branch — Prettier for layout, then ESLint --fix —
  across everything under app/. Use when the user asks to "format the frontend", "run prettier", "fix the lint
  errors", or when npm run lint or npm run format:check has failed and the fix is mechanical. Scoped to the diff,
  so it is fast enough to run before a commit. Do NOT use it as a substitute for the frontend group of
  scripts/check.ps1, which typechecks, tests and builds as well, and do NOT use it on C# files — format-backend
  covers those.
allowed-tools: ["Bash", "Read", "AskUserQuestion"]
---

# Format changed frontend files

Prettier then ESLint over just the files under `app/` this branch touched. The whole-app form is already in
`scripts/check.ps1` under `-Group frontend`; this is that pair scoped to a diff and allowed to write.

**Both tools run from `app/`, not the repo root.** That is where their configs, the ignore file and the
`format`/`lint` scripts live. `git diff` prints repo-root-relative paths, so strip the leading `app/` before
passing them on, and drop anything outside `app/` outright — nothing above it is Prettier's to format.

## Steps

1. **Require the local toolchain, and invoke it with `--no-install`.**

   ```sh
   test -d app/node_modules || echo "run npm install in app/ first"
   ```

   If it is missing, say so and stop. Then call both tools as `npx --no-install <tool>` — never bare `npx`.
   The reason is in the next section and it is the most damaging thing on this page.

2. **Determine the base against `origin/main`, after fetching.**

   ```sh
   git fetch origin --quiet
   BASE=$(git merge-base HEAD origin/main)
   ```

   **Not local `main`** — a worktree's copy is as old as the worktree, and a stale base widens the diff to
   files somebody else already landed, formatting code this branch never touched.

   On `main` in the hub this resolves to `main` and the committed diff is empty; the uncommitted and untracked
   sets below still apply.

3. **Collect the changed files under `app/`** — committed, uncommitted and untracked, deduplicated:

   ```sh
   { git diff --name-only --diff-filter=AMR "$BASE"...HEAD -- 'app/*'
     git diff --name-only --diff-filter=AMR HEAD -- 'app/*'
     git ls-files --others --exclude-standard -- 'app/*' ; } | sort -u
   ```

   Then split what is left into two sets, because the tools do not cover the same files:

   - **Prettier** takes everything. It honors `.prettierignore` for explicitly-named paths, so generated files
     like `app/src/api/schema.d.ts` are skipped without special handling — verified, exit 0.
   - **ESLint** takes only what `eslint.config.js` matches: the renderer sources, plain JS, `scripts/`'s `.mjs`,
     `electron/`'s `.cjs`, and the smoke suite. **Filter this set yourself.** Handed a `.json` or `.css`, ESLint
     does not skip quietly — it emits `File ignored because no matching configuration was supplied` as a
     *warning*, and under `--max-warnings 0` that warning alone fails the run. Read `eslint.config.js` for the
     current list rather than trusting this sentence to have kept up.

4. **Check first, without writing**, from `app/`:

   ```sh
   npx --no-install prettier --check <files…>
   npx --no-install eslint --max-warnings 0 <files…>
   ```

   `--max-warnings 0` is not decoration: a warning gates this repo, so a run that tolerates warnings reports
   green on something CI fails.

   **Read ESLint's exit code before its output.** `1` means lint findings — real, in your code. `2` means ESLint
   itself failed to run, usually a config or resolution problem, and the file list it printed means nothing.

5. **Report, then offer.** Report Prettier's file list and ESLint's findings separately, with rule ids, and
   split the ESLint findings by whether `--fix` can actually resolve them. Then ask the user to choose **Fix** or
   **Skip** through the runtime's user-input facility.

   The two rules likeliest to show up here are **not** auto-fixable and need a human decision, so say so rather
   than letting **Fix** imply it will clear them:

   - `no-restricted-syntax` on hardcoded palette colors. The fix is a semantic token, and *which* token is a
     judgement the rule cannot make.
   - `jsx-a11y/*`. The fix is usually a role or a keyboard handler, and it has to be a **literal attribute** —
     these rules read the source statically, so a correctly-built control that receives its `tabIndex` or
     `onKeyDown` through a spread still reports.

6. **On Fix**, run `npx --no-install prettier --write <files…>` and then
   `npx --no-install eslint --fix --max-warnings 0 <files…>`, in that order, so ESLint sees the formatted text
   and the two cannot fight over the same lines. Re-run step 4 to confirm, report whatever `--fix` could not
   resolve, and stop. Do not loop.

**Leave the fixed files in the working tree** — do not stage, do not commit.

## Why `--no-install`, and why this bites hardest in a worktree

`node_modules` is gitignored, so **a freshly created worktree has none**. In that state a bare `npx` does not
fail — it silently downloads the current registry version and runs *that*. Observed here: a new worktree pulled
ESLint 10.8.1 from the registry, which then crashed on the repo's own config.

The crash is the lucky outcome. The dangerous one is Prettier, which does not crash: a downloaded major
formats to different defaults, `--write` rewrites every changed file to that style, and `npm run format:check`
then fails in CI on precisely the files this skill just "fixed" — with a diff that looks deliberate.

`npx --no-install` removes the whole failure class by refusing to fetch anything. Verified: it exits non-zero in
a worktree with no `node_modules` rather than reaching the network.

**This is gated, not merely advised.** `scripts/check.ps1` greps every skill in the `backend` group and fails on
a bare `npx`, so the rule holds for skills written later by someone who never read this page — which is the only
kind of rule worth having, given that the failure it prevents looks like a successful run.

## Scope notes

- **This does not reach the repo-root docs.** `app/`'s config is the only Prettier config, so `docs/`,
  `CLAUDE.md` and the skills are unformatted by design. `npm run docs:check` is what holds those, and it checks
  references and links, never layout.
- **Type errors are not this skill's job.** `npm run typecheck` is its own gate and neither tool here sees it —
  a file can be perfectly formatted and not compile.
- **Neither is i18n.** A new user-facing string needs a catalog entry, which `npm run i18n:check` gates
  separately; `--fix` will not invent one.
