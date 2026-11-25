---
name: format-backend
description: >-
  Format the C# files changed on the current branch — dotnet format whitespace + style (IDE*) against the
  solution — and offer to apply the fixes. Use when the user asks to "format the backend", "fix the formatting",
  "run dotnet format", or when a build has failed on IDE0055 / IDE0011 / IDE0090 or another style rule whose fix
  is mechanical. Scoped to the diff, so it costs a restore plus a formatter pass rather than the full gate set.
  Do NOT use it as a substitute for the backend group of scripts/check.ps1, which builds and tests as well, and
  do NOT use it on frontend files — format-frontend covers those.
allowed-tools: ["Bash", "Read", "AskUserQuestion"]
---

# Format changed backend files

`dotnet format` over just the C# files this branch touched. The whole-solution form of these two commands is
already in `scripts/check.ps1` under `-Group backend`, in `--verify-no-changes` form; this is that same pair
scoped to a diff and allowed to write — for the moment before a commit when a full run costs too much.

**Use the SDK built-in `dotnet format`, never the `dotnet-format` global tool.** The global tool is deprecated
and predates `.slnx`, so it cannot open this solution at all. A skill carried over from a .NET Framework repo
will say the opposite, for a reason that does not hold here: the built-in used to fault on Framework solutions.

## Steps

1. **Work from the repo root** — `cd "$(git rev-parse --show-toplevel)"`. The paths `git diff` prints are
   repo-root-relative and get passed straight through to `--include`, so the cwd has to match.

2. **Determine the base against `origin/main`, after fetching.**

   ```sh
   git fetch origin --quiet
   BASE=$(git merge-base HEAD origin/main)
   ```

   **Not local `main`.** A worktree's `main` is whatever it was when the worktree was made, and `main` moves
   several times a day now — so a stale local ref silently widens the diff to include files somebody else
   already landed, and the run formats code this branch never touched.

   In the hub on `main` this resolves to `main` itself and the committed-changes diff comes back empty. That is
   correct, not a failure — the uncommitted and untracked sets below still apply.

3. **Collect the changed C# files** — committed, uncommitted and untracked, deduplicated, with deleted paths
   dropped:

   ```sh
   { git diff --name-only --diff-filter=AMR "$BASE"...HEAD -- '*.cs'
     git diff --name-only --diff-filter=AMR HEAD -- '*.cs'
     git ls-files --others --exclude-standard -- '*.cs' ; } | sort -u
   ```

   **Do not filter out the Api project.** It is `Microsoft.NET.Sdk.Web`, and a skill written for .NET Framework
   will skip web projects because the old formatter crashed on them. The .NET 10 SDK does not, and the Api is
   the one project whose public members are gated for documentation — skipping it is precisely backwards.

   Files that are not in the solution are ignored by `dotnet format` without complaint, so they need no
   handling. An empty list means "no C# files changed vs `main`" — report that and stop.

4. **Restore before the style pass. This is not optional — see below. Do not build.**

   ```sh
   dotnet restore SynapticLens.slnx
   ```

5. **Check first, without writing.** Both passes, each changed path its own quoted argument to a single
   `--include`:

   ```sh
   dotnet format whitespace SynapticLens.slnx --verify-no-changes --no-restore --include <files…>
   dotnet format style SynapticLens.slnx --verify-no-changes --severity warn --no-restore --include <files…>
   ```

   `--severity warn` is what CI applies. Without it the style pass reports less than the build enforces, and a
   file can come back clean here and still fail `dotnet build`. Allow ten minutes: the style pass runs analyzers.

6. **Report, then offer.** A clean run exits 0; **findings exit 2**, not 1, so test for non-zero rather than for
   1. Parse the `<path>(<line>,<col>): <severity> <RULE_ID>: …` lines and report the count, the files, and the
   distinct rule ids — the ids are the useful part, because they say whether this is layout or something the
   developer should look at. Then ask the user to choose **Fix** or **Skip** through the runtime's user-input
   facility.

7. **On Fix**, re-run both commands without `--verify-no-changes`, then re-run step 5 to confirm. If it still
   fails, surface what remains and stop. Do not loop.

## Why restore comes first, and why a build must not

`dotnet format style` judges **IDE0005** (unnecessary using directive) against the compilation MSBuild hands it.
With no `project.assets.json` — the normal state of a new worktree, since `obj/` is gitignored — references do
not resolve, so *every* using looks unnecessary. Measured here: **85 phantom IDE0005 errors on a pristine `main`
before a restore, 0 after.** Accepting that "fix" deletes usings the compiler needs, in files the branch never
touched. A wave of IDE0005 across files this branch did not edit is always this, never a real finding.

**A restore is sufficient and a build is not required.** Verified by separating the two: with `obj/` cleaned and
no build at all, `dotnet restore` alone brought the whole-solution style pass to zero IDE0005 and left exactly
the four planted violations standing.

**Do not add a build to this step, however natural the pairing looks.** `EnforceCodeStyleInBuild` plus
`TreatWarningsAsErrors` makes IDE0055, IDE0011 and IDE0008 *build errors* in this repo — so the build fails on
precisely the violations this skill exists to fix. A tree with formatting problems is the only tree this skill
is ever run against, which means a build precondition breaks it exactly when it is needed. Measured: build
before formatting, exit 1 on four style errors; format first, then build, exit 0.

The order is therefore format, then build — and the build passing afterwards is how you know the fix took.
`scripts/check.ps1` restores and builds before formatting for its own reasons and is untouched by this: by the
time it formats, the tree has already compiled.

The whitespace pass is purely syntactic and needs none of this.

**Leave the fixed files in the working tree** — do not stage, do not commit. The diff is the developer's to read,
and a formatter that commits is a formatter whose mistakes arrive pre-approved.

## What this deliberately does not check

Region placement and membership, `<summary>` layout, one type per file, file naming: these are **compiled gates**
in `tests/SynapticLens.Architecture.Tests`, not formatter rules. `MembersSitInTheRightRegionTests` and
`SummaryTagsSitOnTheirOwnLinesTests` read the source and fail the suite.

**Do not re-implement any of them here as a text scan**, however cheap it looks. A hand-rolled brace-depth parser
beside a compiled gate is a second implementation of one rule, and the copy is the one nobody re-reads when the
rule changes. If a convention turns out to be genuinely ungated, the repo's answer is a new Architecture test —
an executable guard, rather than a check that only runs when someone thinks to invoke this skill.
