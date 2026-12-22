# SynapticLens — Going Public

_**What has to happen when the project moves to its public repository.** The move is a new repository holding a
snapshot of this one's tree, **without its history**, and this repository is then deleted. So everything that
exists only on GitHub or in `git log` goes with it: commit messages, issues open and closed, pull request
descriptions and review comments, releases. This file is what makes the move survivable, and it is kept current
until the move happens._

**This is a tracked list of work not yet done, and that is a deliberate exception** to `CONTRIBUTING.md` §8,
which puts such work in GitHub Issues. Issues are the one record the move does not carry, so an item that only
means something after it — CodeQL, the first release's attestation — would be an issue here that dies with the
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
   that will need rewriting by hand. Nothing remains here.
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
published once may be cached or indexed even after it is edited or deleted. Steps 1–4 are done and the
repository is public as of 2026-12-22. Steps 5–7 are the ones that could only be settled on a public repository,
and each gives its own reason: step 5 is decided against, step 6 is done, and step 7 waits for the first release.

1. **Import the tree as one commit whose message says it is a snapshot — done on 2026-11-25.** Nothing before
   that commit exists to say the tree came from the private repository, so its message does. Nothing remains
   here.
2. **Apply every row of `CONTRIBUTING.md`'s "Repository settings that live outside this repo" — done on
   2026-11-25.** Branch protection, the merge settings, the Actions and Dependabot settings, workflow
   permissions and the repository variable match that table, which is the one home for them. The required
   checks go on after the first CI run, because a context has to have reported once before branch protection
   can require it. The contexts required are:

   - `Backend Checks`
   - `Frontend Checks`
   - `Repository Scans`
   - `Dead Code Analysis`
   - `Smoke Test`
   - `Mutation Testing (Changed Code)`
   - `Evaluate CI Scope`
   - `Evaluate Smoke Test Scope`
   - `Smoke Test (Linux)`

   Nothing remains here.
3. **Create the labels — done on 2026-11-25.** The area, kind and status labels in `CONTRIBUTING.md` §8's table
   exist beside GitHub's defaults. Nothing remains here.
4. **Copy the open issues across — done on 2026-11-26.** Every open issue was re-created oldest first with its
   title, labels, body and comments, and each copy was checked text-for-text against its source. One account
   posted the whole copy, so a copied issue's body and each of its comments open with a line naming the
   original author and date. No copy cites an issue number, a decision record, a commit or a branch from the
   private repository: each such pointer became the fact it stood for. Optional auto-update, the one item that
   could not be an issue before this repository existed, is an open issue here. The copy's tooling is deleted,
   since nothing is left for it to copy. Nothing remains here.
5. **Turn on required review from Code Owners — decided against on 2026-12-22.** A public repository does not
   make the rule satisfiable. `.github/CODEOWNERS` names only the maintainer, so the rule would block every pull
   request the maintainer opens, and auto-merge with it, or be bypassed on every merge; an outside contributor's
   pull request cannot merge until the maintainer clicks merge anyway, so it gains nothing there.
   `CONTRIBUTING.md`'s settings section has the argument and what would reopen it. `.github/CODEOWNERS` stays,
   because it still requests the maintainer's review on outside pull requests. Nothing remains here.
6. **Turn on CodeQL code scanning — done on 2026-12-22.** Code scanning needs GitHub Advanced Security on a
   private repository and is free on a public one. The analysis is `check.ps1 -Group codeql`, called weekly by
   `monitoring.yml`'s `CodeQL` job, which uploads its SARIF to code scanning; it asks whether untrusted network
   input reaches disk writes, which nothing else in the pipeline asks. `design.md` has the row. Nothing remains
   here.
7. **Verify the first release's provenance attestation.** `release.yml`'s `Attest build provenance` step runs
   only in a public repository — GitHub refuses attestations to a private one short of Enterprise Cloud — so the
   first tagged release there is the first time it executes at all, and its permissions, the `publish` job's
   download of the `installer` artifact, its subject globs and the notes that quote the verify command have
   been checked by nothing but reading. Done when that release's
   notes carry the command and running it against the downloaded installer and its `.sha256` succeeds.
