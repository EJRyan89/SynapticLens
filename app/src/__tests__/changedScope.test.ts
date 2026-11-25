import { describe, it, expect } from 'vitest'
import {
  hasNoCSharp,
  isDocsOnly,
  touchesMutationToolchain,
} from '../../scripts/lib/changed-scope.mjs'

// The filter this guards decides whether CI skips the smoke suite and the dead-code scan. Its failure is silent
// in the direction that matters: a code change misread as documentation skips exactly the checks that would
// have caught it, and the pull request goes green. So the cases below are mostly about what must NOT be
// classified as documentation.

describe('isDocsOnly', () => {
  it('accepts prose anywhere in the tree', () => {
    expect(isDocsOnly(['CLAUDE.md'])).toBe(true)
    expect(isDocsOnly(['docs/reference/design.md', 'CONTRIBUTING.md'])).toBe(true)
    expect(isDocsOnly(['.claude/skills/orchestrate/SKILL.md'])).toBe(true)
  })

  it('refuses a mixed change, however small the code half', () => {
    expect(isDocsOnly(['README.md', 'src/SynapticLens.Api/Program.cs'])).toBe(false)
    expect(isDocsOnly(['docs/guidelines/code-review.md', 'app/src/App.tsx'])).toBe(false)
  })

  it('refuses the files that decide what the checks themselves do', () => {
    // These are the ones an extension-shaped rule gets wrong by being too clever: none is markdown, and a
    // change to any of them alters the meaning of a run rather than describing it.
    expect(isDocsOnly(['scripts/check.ps1'])).toBe(false)
    expect(isDocsOnly(['.github/workflows/ci.yml'])).toBe(false)
    expect(isDocsOnly(['app/knip.jsonc'])).toBe(false)
    expect(isDocsOnly(['SynapticLens.slnx.DotSettings'])).toBe(false)
    expect(isDocsOnly(['app/package-lock.json'])).toBe(false)
  })

  it('refuses markdown another group already gates', () => {
    // Docs-only means "markdown only the `docs` group validates". These are prose by extension and are owned
    // elsewhere, so classifying them as documentation would skip the one check that reads them.
    // Prettier runs over `app/` and formats Markdown, so this is the frontend group's `format:check`.
    expect(isDocsOnly(['app/README.md'])).toBe(false)
    expect(isDocsOnly(['app/smoke/README.md'])).toBe(false)
    // Generated evidence: the backend conformance suite rebuilds this file and fails on a hand edit.
    expect(isDocsOnly(['docs/reference/conformance-traceability.md'])).toBe(false)
    // The list of supported standards, which the backend Hl7.Core suite regenerates from the catalogues.
    expect(isDocsOnly(['docs/reference/supported-standards.md'])).toBe(false)
    // And the exclusion is the whole diff's business, not just its own: one such path is enough.
    expect(isDocsOnly(['CLAUDE.md', 'app/README.md'])).toBe(false)
  })

  it('accepts a nested CLAUDE.md, which the app exclusion deliberately does not cover', () => {
    // The exclusion exists because Prettier formats Markdown under `app/`, and `app/.prettierignore` excludes
    // CLAUDE.md — so no frontend step reads one and the reason does not reach it. `check-ai-config.mjs` does
    // read it, and that is in the `docs` group, which a documentation-only run still executes.
    expect(isDocsOnly(['app/src/CLAUDE.md'])).toBe(true)
    expect(isDocsOnly(['CLAUDE.md', 'app/src/CLAUDE.md'])).toBe(true)
    // The carve-out is that file, not a licence for the tree: prose beside it is still gated by format:check.
    expect(isDocsOnly(['app/src/CLAUDE.md', 'app/src/README.md'])).toBe(false)
  })

  it('still accepts the markdown that sits beside an excluded path', () => {
    // One exclusion is a tree and the other a single generated file, so prose beside either keeps the fast
    // path — including the resource provenance files under `src/`, which nothing but the docs group reads.
    expect(isDocsOnly(['docs/reference/design.md'])).toBe(true)
    expect(isDocsOnly(['docs/reference/spec-conformance.md'])).toBe(true)
    expect(isDocsOnly(['README.md'])).toBe(true)
    expect(isDocsOnly(['src/SynapticLens.Hl7.Core/Resources/mdc-terms.provenance.md'])).toBe(true)
  })

  it('refuses a file merely containing .md rather than ending in it', () => {
    expect(isDocsOnly(['src/Md.cs'])).toBe(false)
    expect(isDocsOnly(['app/src/markdown.ts'])).toBe(false)
    expect(isDocsOnly(['docs/.md.backup'])).toBe(false)
  })

  it('treats an empty or blank diff as not docs-only, so an unreadable diff runs everything', () => {
    // "We could not work out what changed" must land on the safe side, which is the full check set.
    expect(isDocsOnly([])).toBe(false)
    expect(isDocsOnly([''])).toBe(false)
    expect(isDocsOnly(['   '])).toBe(false)
  })

  it('ignores surrounding whitespace, which a line-split diff carries', () => {
    expect(isDocsOnly([' CLAUDE.md ', 'docs/x.md\r'])).toBe(true)
  })
})

// `hasNoCSharp` decides whether the diff-scoped mutation job runs. Its failure is silent in the *opposite*
// direction to isDocsOnly's: being wrong costs about 48 seconds of a run that finds nothing, never a missed
// defect. So these cases are mostly about not skipping when there is genuinely something to mutate.

describe('hasNoCSharp', () => {
  it('is true for the changes that produce no mutants', () => {
    // The batched dependency pull request, which is the case this exists for: real work, no C#.
    expect(hasNoCSharp(['Directory.Packages.props', 'app/package-lock.json'])).toBe(true)
    expect(hasNoCSharp(['.github/workflows/ci.yml', 'scripts/check.ps1'])).toBe(true)
    expect(hasNoCSharp(['app/src/App.tsx', 'app/src/index.css'])).toBe(true)
    expect(hasNoCSharp(['CLAUDE.md'])).toBe(true)
  })

  it('is false when any C# changed, however small the share', () => {
    expect(hasNoCSharp(['README.md', 'src/SynapticLens.Hl7.Core/Hl7Validator.cs'])).toBe(false)
    expect(hasNoCSharp(['app/package-lock.json', 'src/SynapticLens.Api/Program.cs'])).toBe(false)
  })

  it('is false for a test-only change, because Stryker re-tests what a changed test covers', () => {
    // The half that an "only src matters" rule would get wrong: a changed test can start or stop killing
    // mutants it already covered, and `--since` re-tests them for exactly that reason.
    expect(hasNoCSharp(['tests/SynapticLens.Hl7.Core.Tests/Hl7ValidatorTests.cs'])).toBe(false)
  })

  it('is false when the diff is empty or unknown, so the job runs', () => {
    // Fail safe: "we could not work out what changed" must not be the thing that skips the check.
    expect(hasNoCSharp([])).toBe(false)
    expect(hasNoCSharp([''])).toBe(false)
    expect(hasNoCSharp(['   '])).toBe(false)
  })
})

// `touchesMutationToolchain` is the other half of the mutation job's condition: `hasNoCSharp` says there is
// nothing to mutate, and this says the run itself changed, so the job runs a probe instead of skipping. Each
// path decides what a mutation run *does*, which is the distinction the pair exists to draw.

describe('touchesMutationToolchain', () => {
  it('is true for each file that decides what a mutation run does', () => {
    // The version of Stryker itself — the case that shipped unexercised.
    expect(touchesMutationToolchain(['.config/dotnet-tools.json'])).toBe(true)
    // The config Stryker reads, which carries the floor.
    expect(
      touchesMutationToolchain(['tests/SynapticLens.Hl7.Core.Tests/stryker-config.json']),
    ).toBe(true)
    // Every argument Stryker is given, and the guards that judge its report.
    expect(touchesMutationToolchain(['scripts/check.ps1'])).toBe(true)
  })

  it('is true when one such path travels with others, because one is enough', () => {
    expect(touchesMutationToolchain(['app/package-lock.json', '.config/dotnet-tools.json'])).toBe(
      true,
    )
  })

  it('is false for the infrastructure that does not decide what a mutation run does', () => {
    // A workflow change is already exercised by the run judging it: a `pull_request` run executes the
    // workflow from the pull request's own head.
    expect(touchesMutationToolchain(['.github/workflows/ci.yml'])).toBe(false)
    // Package and lock files reach the build, not the mutation run's arguments.
    expect(touchesMutationToolchain(['Directory.Packages.props'])).toBe(false)
    expect(touchesMutationToolchain(['app/package-lock.json'])).toBe(false)
    expect(touchesMutationToolchain(['scripts/package.ps1'])).toBe(false)
    expect(touchesMutationToolchain(['CLAUDE.md'])).toBe(false)
  })

  it('is false for a path merely containing one of the names', () => {
    expect(touchesMutationToolchain(['docs/reference/check.ps1.md'])).toBe(false)
    expect(touchesMutationToolchain(['app/scripts/lib/stryker-config.json.bak'])).toBe(false)
  })

  it('is false for an empty or blank diff, which the job already runs for', () => {
    // `hasNoCSharp` answers false there, so the full diff run happens and this predicate is not consulted.
    expect(touchesMutationToolchain([])).toBe(false)
    expect(touchesMutationToolchain([''])).toBe(false)
    expect(touchesMutationToolchain(['   '])).toBe(false)
  })

  it('ignores surrounding whitespace, which a line-split diff carries', () => {
    expect(touchesMutationToolchain([' scripts/check.ps1 '])).toBe(true)
    expect(touchesMutationToolchain(['.config/dotnet-tools.json\r'])).toBe(true)
  })
})

// The pair is what `ci.yml` evaluates, and neither predicate alone states the behaviour being fixed: the job
// runs when there is C# to mutate **or** when the run itself changed, and only the second was missing. A
// Stryker bump satisfying both is the pull request that went green having mutated nothing.

describe('the mutation job condition', () => {
  const runsMutation = (paths: string[]) => !hasNoCSharp(paths) || touchesMutationToolchain(paths)

  it('runs a probe for a tool-only change, which used to skip entirely', () => {
    const strykerBump = ['.config/dotnet-tools.json']
    expect(hasNoCSharp(strykerBump)).toBe(true) // nothing to mutate from the diff
    expect(touchesMutationToolchain(strykerBump)).toBe(true) // but the tool changed
    expect(runsMutation(strykerBump)).toBe(true)
  })

  it('still skips a change that neither mutates nor alters the run', () => {
    const frontendOnly = ['app/src/App.tsx', 'app/src/index.css']
    expect(runsMutation(frontendOnly)).toBe(false)
  })

  it('still runs the diff-scoped run whenever C# changed, toolchain or not', () => {
    expect(runsMutation(['src/SynapticLens.Hl7.Core/Hl7Validator.cs'])).toBe(true)
    expect(runsMutation(['scripts/check.ps1', 'src/SynapticLens.Hl7.Core/Hl7Path.cs'])).toBe(true)
  })
})
