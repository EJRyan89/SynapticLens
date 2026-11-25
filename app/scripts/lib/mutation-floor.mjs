// Keeps the two documented mutation floors honest against the files that actually enforce them.
//
// The failure this exists to catch has happened: `Invoke-Mutation`'s comment said `break` was 0 and that the
// score did not gate, for the two weeks after the floor was raised to 70. Nothing caught it, because a comment
// is not a gate. That copy was deleted rather than pinned, which left `design.md`'s copy unpinned — and
// `design.md` is the one place both numbers are *argued from* rather than merely mentioned.
//
// **Why the copy exists at all**, given `commands.md` states the opposite policy for coverage thresholds
// ("stated only in the file each runner reads … and deliberately nowhere else"): for coverage the numbers are
// incidental to the prose, while here they *are* the prose. The section exists to contrast a codebase floor of
// 70 against a diff floor of 0, and a reader who cannot see both numbers cannot follow the argument. A copy
// that earns its place is a copy that needs pinning.
//
// **Two stereotyped phrases, and deliberately no prose parsing** — the same line `rule-inventory.mjs` draws.
// Inferring which numbers in a document are threshold claims needs heuristics, and a heuristic gate gets
// weakened until it stops meaning anything. A claim written some other way is a gap this does not cover; a
// claim written the normal way with a stale number is the failure that has actually occurred.
//
// **`docs/adr/` is deliberately not read.** A decision record states a decision at a date; if the floor moves,
// the record stays true and a new one supersedes it. Pinning a dated record to a live value is backwards.

/** The codebase floor, as `design.md` states it: "enforces the floor of 70", wrapped or bolded or neither. */
const CODEBASE_CLAIM = /floor\s+of\s+\*{0,2}(\d+)/gi

/** The diff run's override, as `design.md` states it: "Its floor is overridden to 0". */
const DIFF_CLAIM = /floor\s+is\s+overridden\s+to\s+\*{0,2}(\d+)/gi

/** Stryker's own break threshold, which is the only thing that makes the monthly run fail on a score. */
const CONFIG_KEY = 'stryker-config'

// The diff run's override as `check.ps1` *passes* it: `@('--break-at', '0')`. The quoted-pair form is required
// rather than incidental — `Invoke-Mutation` also discusses `--break-at 0` in two comments above the line that
// passes it, and a looser pattern reads the first of those instead. Pinning a document against a comment is the
// same mistake as pinning it against the doc: neither is the thing that runs.
const BREAK_AT_ARGUMENT = /'--break-at'\s*,\s*'(\d+)'/

/**
 * The uncompilable-mutant ceiling, as `design.md` states it: "a ceiling of 226".
 *
 * Pinned for the same reason as the floors: the section argues from the number — a mutant that will not compile
 * costs its whole method, so how many do is the claim — and a stale copy here reads as a measurement nobody has
 * re-taken. It is also the number most likely to move, since it moves whenever the source shapes do.
 */
const CEILING_CLAIM = /ceiling\s+of\s+\*{0,2}(\d+)/gi

/**
 * The ceiling as `check.ps1` holds it: `[int]$compileErrorCeiling = 226`.
 *
 * The assignment rather than any mention, following `--break-at` above: `Invoke-Mutation`'s comment beside it
 * discusses the measured figures, and pinning a document against a comment pins prose to prose.
 */
const CEILING_ASSIGNMENT = /\[int\]\$compileErrorCeiling\s*=\s*(\d+)/

/** Every number a pattern claims in a document, in the order they appear. */
function readClaims(text, pattern) {
  return Array.from(text.matchAll(pattern), (match) => Number(match[1]))
}

/**
 * The floors as enforced: `codebase` from Stryker's config, `diff` from the override `check.ps1` passes.
 *
 * Either is `null` when its source cannot be read. That case is reported rather than defaulted — a check
 * comparing a document against nothing passes for free, which is the shape this whole file exists to refuse.
 */
export function readEnforcedFloors({ strykerConfig, checkScript }) {
  const override = BREAK_AT_ARGUMENT.exec(checkScript ?? '')
  const ceiling = CEILING_ASSIGNMENT.exec(checkScript ?? '')
  return {
    codebase: readBreakThreshold(strykerConfig),
    diff: override === null ? null : Number(override[1]),
    ceiling: ceiling === null ? null : Number(ceiling[1]),
  }
}

/** Stryker's `break` threshold, or null when the config is unreadable or does not set one. */
function readBreakThreshold(strykerConfig) {
  try {
    const threshold = JSON.parse(strykerConfig)?.[CONFIG_KEY]?.thresholds?.break
    return typeof threshold === 'number' ? threshold : null
  } catch {
    return null
  }
}

/**
 * Drift between the enforced floors and the documented ones, as human-readable failures.
 *
 * `inventoryDoc` is where both numbers are argued from, so it must state each of them and state them correctly.
 * `narrativeDocs` may mention either or neither, but a number they do state has to be right — the same tiering
 * `rule-inventory.mjs` and `gate-inventory.mjs` use, for the same reason: a summary is allowed to be partial and
 * is never allowed to be wrong.
 */
export function findFloorDrift({ strykerConfig, checkScript, inventoryDoc, narrativeDocs = [] }) {
  const { codebase, diff, ceiling } = readEnforcedFloors({ strykerConfig, checkScript })
  const failures = []

  if (ceiling === null) {
    failures.push(
      'the uncompilable-mutant ceiling could not be read from scripts/check.ps1 — expected ' +
        '`[int]$compileErrorCeiling = <n>` in Invoke-Mutation, so nothing here could be checked against it',
    )
  }

  if (codebase === null) {
    failures.push(
      'the mutation floor could not be read from tests/SynapticLens.Hl7.Core.Tests/stryker-config.json — ' +
        `expected a number at ["${CONFIG_KEY}"].thresholds.break, so nothing here could be checked against it`,
    )
  }
  if (diff === null) {
    failures.push(
      "the diff run's floor could not be read from scripts/check.ps1 — expected a `--break-at` argument in " +
        'Invoke-Mutation, so nothing here could be checked against it',
    )
  }

  const check = (document, pattern, enforced, what, source, required) => {
    if (enforced === null) {
      return
    }
    const claims = readClaims(document.text, pattern)
    if (claims.length === 0) {
      if (required) {
        failures.push(
          `${document.name} no longer states ${what}, so this check would pass by saying nothing. State it, ` +
            `or move the claim and this check together`,
        )
      }
      return
    }
    for (const claimed of claims) {
      if (claimed !== enforced) {
        failures.push(
          `${document.name} says ${what} is ${claimed}, but ${source} enforces ${enforced}`,
        )
      }
    }
  }

  check(
    inventoryDoc,
    CODEBASE_CLAIM,
    codebase,
    'the codebase mutation floor',
    'stryker-config.json',
    true,
  )
  check(inventoryDoc, DIFF_CLAIM, diff, "the diff run's floor", "check.ps1's `--break-at`", true)
  check(
    inventoryDoc,
    CEILING_CLAIM,
    ceiling,
    'the uncompilable-mutant ceiling',
    "check.ps1's `$compileErrorCeiling`",
    true,
  )
  for (const document of narrativeDocs) {
    check(
      document,
      CODEBASE_CLAIM,
      codebase,
      'the codebase mutation floor',
      'stryker-config.json',
      false,
    )
    check(document, DIFF_CLAIM, diff, "the diff run's floor", "check.ps1's `--break-at`", false)
    check(
      document,
      CEILING_CLAIM,
      ceiling,
      'the uncompilable-mutant ceiling',
      "check.ps1's `$compileErrorCeiling`",
      false,
    )
  }

  return failures
}
