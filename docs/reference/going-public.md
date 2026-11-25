# SynapticLens — Going Public

_**What has to happen when the project moves to its public repository.** The move is a new repository holding a
snapshot of this one's tree, **without its history**, and this repository is then deleted. So everything that
exists only on GitHub or in `git log` goes with it: commit messages, issues open and closed, pull request
descriptions and review comments, releases. This file is what makes the move survivable, and it is kept current
until the move happens._

**This is a tracked list of work not yet done, and that is a deliberate exception** to `CONTRIBUTING.md` §8,
which puts such work in GitHub Issues. Issues are the one record the move does not carry, so an item that only
means something after it — required review, CodeQL, auto-update — would be an issue here that dies with the
repository. It is not the untracked backlog file `rejected.md` rejects: that one worked only for the checkout
holding it, and this one travels with the tree. Anything that can move *before* the move stays an issue.

**Two rules hold until then, so this list does not grow**, and both are in `CONTRIBUTING.md` §8: the reasoning
for a change never lives *only* in a commit message, an issue or a pull request, and no tracked file cites this
repository's issues or pull requests by number — `check-issue-refs.mjs` fails `docs:check` on one, because the
new repository's numbering starts again and a cited number there names nothing, or something unrelated.

## Before the import

1. **Rescue what only this repository holds — done on 2026-09-28; do not run it again.** Every commit message,
   every pull request description written by hand, and every issue with its comments was read against the
   tracked documents and code comments, and the reasoning found nowhere else was written into the one that owns
   its subject. The rules above keep new material from accumulating, so the pass does not need repeating. **The
   one item it left goes across as an issue comment**: the plain-language request set that evaluates an
   assistant for `GenerationSpec` — 32 requests, each graded expressible or a gap — lives in the comments of the
   issue that evaluates that assistant, which stays open and is copied with them (step 4 of setting up). Its
   eventual home is code, an executable class in `SynapticLens.Conformance.Tests`, and writing it is that
   issue's work in the public repository. Nothing remains here.
2. **Decide whether the HL7-derived tables are published — decided on 2026-11-24: they are, as they are.**
   `standards/README.md` records the decision for the public repository, what the tables are, and what removing
   them would still involve; `LICENSE` and `README.md` say which bundled data the MIT grant does not cover. The
   PAM [ITI-31] profiles that carry no grant are the same question at a smaller scale, and their fallback is in
   `docs/reference/rejected.md`. Nothing remains here.
3. **Reset the decision records — done on 2026-11-24.** The records written for an audience of one are deleted.
   The two kinds a reader outside the project needs are in `docs/reference/`: the three conformance rulings in
   `conformance-rulings.md`, for a device vendor disputing a verdict, and the basis for redistributing the
   unlicensed PAM profiles in `licence-basis.md`, for a rights holder asking. Every citation of a deleted record
   either names the document that now holds its reasoning or carries that reasoning itself, and the PAM
   provenance files were regenerated from their importer rather than edited. `docs/adr/` stays as the home for
   decisions taken in the public repository, numbered from 0001. Nothing remains here.
4. **Sweep the open issues — decided on 2026-11-25: every open issue is copied across as it stands**, the ones
   waiting on a decision included, in step 4 of setting up. That holds for an issue opened after this date too:
   one left open needs nothing written here, because the copy carries its body and comments, and one closed as
   not planned first takes its reasoning into a tracked document. The copy's dry run lists every pointer in them
   that will need rewriting by hand. [Issues to open in the new repository](#issues-to-open-in-the-new-repository)
   is for work that cannot be an issue until the new repository exists. Nothing remains here.
5. **Run `pwsh -NoProfile -File scripts/check.ps1` — done on 2026-11-25.** The default set passes on the tree
   that is imported, `docs:check` included, which is where a stray citation fails. Nothing remains here.
6. **Keep what is wanted from the releases — done on 2026-11-25: there is nothing to keep.** This repository has
   no releases, so no installer exists only there. Nothing remains here.
7. **Write the required-check contexts into step 2 below — done on 2026-11-25.** They are read from this
   repository's branch protection with the `gh api` command in `CONTRIBUTING.md`'s settings section, which is
   how they are read everywhere else, because a written list drifts. The remote they are read from is the thing
   being deleted, so step 2 is the one place they are written down. Nothing remains here.

## Setting up the new repository

**The new repository is created private and stays private through steps 1–4.** Anything the copy gets wrong is
then fixed before it can be seen, cached or indexed, which a public repository cannot offer: an issue body
published once may be cached or indexed even after it is edited or deleted. It is made public once step 4's copy
is confirmed, by comparing it against this repository, which still exists at that point. Steps 5–7 need it public
and each gives its own reason.

1. **Import the tree as one commit whose message says it is a snapshot** of the private repository, because
   nothing before it exists to say so.
2. **Apply every row of `CONTRIBUTING.md`'s "Repository settings that live outside this repo"** — branch
   protection, the merge settings, workflow permissions, the repository variable. That table is the one home
   for them. Add the required checks **after** the first CI run: a context has to have reported once before
   branch protection can require it. The contexts this repository requires are:

   - `Backend Checks`
   - `Frontend Checks`
   - `Repository Scans`
   - `Dead Code Analysis`
   - `Smoke Test`
   - `Mutation Testing (Changed Code)`
   - `Evaluate CI Scope`
   - `Evaluate Smoke Test Scope`
   - `Smoke Test (Linux)`
3. **Create the labels** in `CONTRIBUTING.md` §8's table. GitHub's defaults already exist; the area, kind and
   status labels do not.
4. **Copy the open issues across, before this repository is deleted**, with `app/scripts/copy-open-issues.mjs`.
   GitHub cannot transfer an issue from a private repository to a public one, so each issue is re-created
   instead:
   - oldest first, with its title, body and labels;
   - its body opening with a line naming who opened it and when, and each comment re-posted as a comment
     opening with a line naming its author and date, because one account posts the whole copy. A login is
     written without `@`, which would notify that account of every issue copied;
   - issues labelled `scheduled-failure` are left out, since the reporter opens its own.

   Every `#N` and every link to a copied issue is rewritten through the map from old numbers to new, which the
   script keeps in its `--state` file. Everything else that points back here is a pointer the script reports
   and refuses to copy until it is resolved by hand. A reference to an issue that was not copied becomes the
   fact it stood for, because its number would name something else there. **A decision record cited by number
   is the same case**: the records here are deleted and the new repository numbers its own from 0001, so an
   `ADR-NNNN` in a copy would name a different decision there. Each becomes the document that now holds its
   reasoning, as step 3 before the import did for the tracked files. A commit hash or a branch name from here
   names nothing there, so a copy keeps what it showed rather than the pointer to it. Each replacement goes in an
   overrides file, `{ "<old number>": [{ "find": "…", "replace": "…" }] }`, written at the time of the move and
   never tracked, because the issues it describes go on changing until then.

   Run it dry until it is clean — it writes nothing, prints every issue as it would be posted, and exits 1
   while a pointer or a target label is missing:

   ```sh
   node app/scripts/copy-open-issues.mjs --from <this repo> --to <new repo> --overrides <file>
   ```

   Then add `--state <file> --apply`. A run that stops is resumed by running the same command again. Open the
   entries under [Issues to open in the new repository](#issues-to-open-in-the-new-repository) in the same pass.

   The copy is checked against this repository rather than rehearsed on a throwaway one, because this repository
   stays until the check, `--state` makes the copy resumable, and a body that came out wrong is fixed by editing it.

   Done when every open issue here has a copy there, no copy cites an issue number, a decision record, a commit
   or a branch from here, and the script and `app/scripts/lib/issue-copy.mjs` are deleted from the new
   repository with their test, since nothing is left for them to copy, and the comparison against this
   repository agrees. The new repository is made public at that point, before step 5.
5. **Turn on required review from Code Owners.** It could not be satisfied here: GitHub never accepts an
   approval from a pull request's author, so with one maintainer the rule would block or be bypassed on every
   merge. On a public repository outside contributions have an author who is not the maintainer, which is what
   makes it satisfiable. `CONTRIBUTING.md`'s settings section has the traps, including that an owner GitHub
   cannot resolve is silently treated as no owner. Done when a test pull request shows Code Owner review as
   required.
6. **Restore CodeQL.** Code scanning needs GitHub Advanced Security on a private repository, which is why
   `design.md` records it as removed rather than disabled; on a public one it is free. Restoring it is not a
   revert: workflow parity has no exemptions, so the analysis runs as a `check.ps1` invocation. It answers the
   highest-value question available here — untrusted network input reaching disk writes — which nothing else in
   the pipeline asks. Done when it runs on schedule, uploads findings, and passes workflow parity.
7. **Verify the first release's provenance attestation.** `release.yml`'s `Attest build provenance` step runs
   only in a public repository — GitHub refuses attestations to a private one short of Enterprise Cloud — so the
   first tagged release there is the first time it executes at all, and its permissions, the `publish` job's
   download of the `installer` artifact, its subject globs and the notes that quote the verify command have
   been checked by nothing but reading. Done when that release's
   notes carry the command and running it against the downloaded installer and its `.sha256` succeeds.

## Issues to open in the new repository

Each becomes an issue there, written from what is here; the reasoning stays in this file until it does.

- **Offer optional auto-update through `electron-updater` and GitHub Releases.** An installed copy finds,
  downloads and applies a newer release when the user opts in. It needs the public repository because the
  GitHub provider cannot read a private one's releases without a token built into every installer, and it
  needs code signing next: unsigned, an update's only integrity check comes from the same release page it
  downloads from. macOS also needs a Developer ID and a `zip` target, because Squirrel.Mac refuses an ad-hoc
  signed app; Linux needs an AppImage target, because `dir` is not updatable. **One trap to design around**:
  `before-quit` in `app/electron/main.cjs` kills the API without waiting for it to exit, and the installer
  overwrites `resources/api`, so an update can fail on files the API — or a worker it started — still holds
  open. The opt-in key goes in both settings-defaults copies, which `settingsDefaultsParity.test.ts` holds
  equal.
