<!-- This description becomes the commit message on main: the squash takes the title as the subject and this
     text as the body, and the branch's own commit messages are not kept. Write it for a reader of git log,
     keep it current until the merge, and delete every comment in this template before opening — a comment
     left here lands in the commit.
     - The reasoning may be repeated here, but it is never only here: a design decision goes in
       docs/reference/design.md and a trap a bug taught in docs/guidelines/code-review.md, in this change.
     - Put "Closes #N" on its own line when this ships an issue. This description is the one place a number
       belongs; no tracked file cites an issue or pull request by number.
     - No AI-attribution lines: no Co-Authored-By trailer, no session link, no "Generated with" footer. -->

## What and why

<!-- The problem and the behaviour chosen. Say why, not only what. -->

## Changes

<!-- The notable changes and the components they touch. -->

-

## Implications

<!-- User-visible, compatibility or security implications: a changed command, setting, wire behaviour or trust
     boundary, a promise in docs/reference/spec-conformance.md, or one side of a parity pair. Write "None" when
     there are none. -->

## Validation

<!-- What ran and passed, as plain statements rather than checkboxes, which read as noise in git log:
     scripts/check.ps1's default set, the smoke suite on a runner for a change to the packaged app, the Electron
     shell or the flows, and the tests added or changed. Name any check that could not run, and why. -->
