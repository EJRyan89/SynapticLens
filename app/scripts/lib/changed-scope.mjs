// Decides whether a set of changed paths is documentation only, so CI can skip the checks that documentation
// cannot break. Pure and separately tested, because the failure mode is silent in the dangerous direction: a
// code change misread as documentation skips the very checks that would have caught it.
//
// **Fail safe, not fail open.** The rule is an allow-list — docs-only means *every* changed path is recognised
// as documentation. Anything unrecognised, including a path shape nobody thought of, runs the full set. A
// deny-list would invert that and let each new file type through unexamined.
//
// Markdown is the whole allow-list on purpose. `.claude/skills/**.md`, `CLAUDE.md` and `docs/**` are prose; but
// `scripts/check.ps1`, `.github/workflows/**`, `app/knip.jsonc` and `SynapticLens.slnx.DotSettings` decide what
// the checks *do*, and a change to any of them must run everything. Keeping the list to one extension means
// there is no second category to reason about later.
//
// **Documentation-only means Markdown that only the `docs` group validates**, which is narrower than Markdown.
// The skip is what makes it so: a documentation-only pull request runs `check.ps1 -Group docs` and nothing else,
// so a `.md` file some *other* group reads would go unchecked with every gate green. Each such file is
// subtracted below by the gate that owns it rather than by a category — a new one is one more line, and the
// question to ask of any new prose file is simply "does another group read this".

/** Paths that count as documentation. */
const DOCS = /\.md$/i

/**
 * Markdown another group already gates, so a change to one is not documentation-only however it is spelled.
 * Each entry names the check that would be skipped, because that is the fact that makes it an exception.
 */
const GATED_ELSEWHERE = [
  // Prettier runs over `app/` and formats Markdown, so this is the frontend group's `format:check` — except
  // for `CLAUDE.md`, which `app/.prettierignore` excludes so one document set keeps one emphasis convention.
  // The carve-out tracks that reason rather than the tree: no frontend step reads a nested guidance file, and
  // `check-ai-config.mjs` does, which is in the `docs` group and so runs on exactly this change.
  /^app\/(?!.*CLAUDE\.md$)/i,
  // Generated evidence: the backend conformance suite rebuilds it and fails the run on a hand edit.
  /^docs\/reference\/conformance-traceability\.md$/i,
  // Generated from the profile catalogues: the backend Hl7.Core suite rebuilds it and fails on a hand edit.
  /^docs\/reference\/supported-standards\.md$/i,
]

/**
 * True when every path is documentation and there is at least one, so CI may skip the code-only checks.
 * An empty list is not docs-only: nothing changed is not the same as only prose changed, and the safe answer
 * to "we could not work out the diff" is to run everything.
 */
export function isDocsOnly(paths) {
  const changed = paths.filter((p) => p.trim() !== '')
  return (
    changed.length > 0 &&
    changed.every((p) => DOCS.test(p.trim()) && !GATED_ELSEWHERE.some((r) => r.test(p.trim())))
  )
}

/** C# sources — the only files Stryker can produce or re-test a mutant for. */
const CSHARP = /\.cs$/i

/**
 * True when the diff is known to contain no C# at all, so mutation testing has nothing to do.
 *
 * The predicate is deliberately wider than "documentation only" and wider than "package updates": a pull
 * request touching only the frontend, only workflows, only `Directory.Packages.props`, or only prose produces
 * no mutants and re-tests none, because Stryker's `--since` works from changed *files*. Both halves matter —
 * a changed `src` file is what creates mutants to test, and a changed test file is what makes Stryker re-test
 * the mutants that test covers — and both are `.cs`, so one extension covers the pair.
 *
 * **Fail safe in the opposite direction to `isDocsOnly`.** There the risk is skipping a check that was needed;
 * here it is skipping a run that would have found nothing, so an empty or unreadable diff answers false and the
 * job runs. Being wrong then costs Stryker's fixed build-and-analysis floor rather than a missed defect.
 */
export function hasNoCSharp(paths) {
  const changed = paths.map((p) => p.trim()).filter((p) => p !== '')
  return changed.length > 0 && !changed.some((p) => CSHARP.test(p))
}

/**
 * Files that decide what a mutation run *does*, as opposed to what it looks at. Each entry names the part of
 * the run it controls, because that is what makes it a member rather than merely adjacent infrastructure.
 */
const MUTATION_TOOLCHAIN = [
  // Pins the version of Stryker itself. The case this exists for: 4.16.0 → 5.0.0 landed with the mutation job
  // skipped, because a tool manifest is not C#.
  /^\.config\/dotnet-tools\.json$/i,
  // The configuration Stryker reads, including the floor the monthly run enforces. Matched by name rather than
  // by its one path, so moving the file cannot silently stop matching — the suffix anchor still refuses
  // `stryker-config.json.bak` and anything merely containing the name.
  /(^|\/)stryker-config\.json$/i,
  // Builds every argument Stryker is given and judges the report it writes: the diff's file selection, the
  // character spans, `--break-at`, and the guards that tell "the tool ran" from "the tool checked something".
  /^scripts\/check\.ps1$/i,
]

/**
 * True when the diff changes the mutation toolchain, so a run proves the tool still works even though the diff
 * produces no mutants of its own.
 *
 * Read with `hasNoCSharp` rather than instead of it: that one says there is nothing in the diff to mutate, and
 * this says the run itself changed. `ci.yml` runs the mutation job when either is answered in the job's favour,
 * and picks the probe when the first is true.
 *
 * **Fail safe in the same direction as `hasNoCSharp`**: being wrong here costs a short run that finds nothing,
 * never a missed defect. An empty or unreadable diff answers false because `hasNoCSharp` already answers false
 * for it, and the full diff-scoped run is the safe outcome there.
 */
export function touchesMutationToolchain(paths) {
  return paths
    .map((p) => p.trim())
    .filter((p) => p !== '')
    .some((p) => MUTATION_TOOLCHAIN.some((r) => r.test(p)))
}
