// Keeps the documented analyzer-rule inventory honest against `.editorconfig`.
//
// The failure this exists to catch is real and has happened twice: a rule's severity changes in `.editorconfig`
// while the prose in `coding-guidelines.md` still describes the old regime (layout was tagged [convention] for a
// while after `IDE0055` began failing the build). `docs:check` verifies that paths resolve; nothing verified that
// the *rules* the docs describe are the rules that are actually enforced.
//
// Two directions are checked, and only these two — deliberately no prose parsing. Inferring [gated] vs
// [convention] from surrounding sentences needs heuristics (a [gated] bullet legitimately mentions a rule that is
// `none`, e.g. "IDE0058 is deliberately none"), and a heuristic gate gets weakened until it stops meaning
// anything. Mislabelling a rule that *is* listed stays a review concern.

/** Rules the docs may name that are not `dotnet_diagnostic` entries, with where they are actually enforced. */
const ENFORCED_ELSEWHERE = {
  CS1591:
    'compiler warning; NoWarn in Directory.Build.props, re-enabled by SynapticLens.Api.csproj',
  CS9113: 'compiler error for an unread primary-constructor parameter',
  // The audit rules are named by the docs but are deliberately *not* build-failing: WarningsNotAsErrors in
  // Directory.Build.props exempts them from TreatWarningsAsErrors, so they stay warnings. They are listed here
  // because the check only asks "is this rule real and accounted for", not "does it fail the build".
  // Raised by `dotnet restore --locked-mode` when a packages.lock.json no longer matches the project's
  // dependencies. It is a restore error rather than an analyzer rule, so .editorconfig has no say in it;
  // check.ps1's `restore (locked)` step is what makes it reachable.
  NU1004: 'lock file out of date; restore error surfaced by check.ps1 restoring with --locked-mode',
  NU1901: 'NuGet restore-time vulnerability audit (low); warning by WarningsNotAsErrors',
  NU1902: 'NuGet restore-time vulnerability audit (moderate); warning by WarningsNotAsErrors',
  NU1903: 'NuGet restore-time vulnerability audit (high); warning by WarningsNotAsErrors',
  NU1904: 'NuGet restore-time vulnerability audit (critical); warning by WarningsNotAsErrors',
  IDE1006:
    'naming; severity comes from the dotnet_naming_rule.* block, not a dotnet_diagnostic line',
  RS0030: 'BannedApiAnalyzers, configured by its package and BannedSymbols.txt',
  CA1826: 'enabled by AnalysisLevel=latest-Recommended rather than set explicitly',
  CA1829: 'enabled by AnalysisLevel=latest-Recommended rather than set explicitly',
  CA2012: 'enabled by AnalysisLevel=latest-Recommended rather than set explicitly',
  VSTHRD110:
    'shipped on by the VS Threading analyzers; named in the docs as half of the ValueTask mocking exception',
  // StyleCop rules, named in the guidelines because they are the canonical statement of the two file-organisation
  // conventions — but StyleCop is not a dependency here, so the rules are gated by tests instead of an analyzer.
  SA1402:
    'StyleCop, not referenced; named only to say the repo does NOT take it (see FileNamedAfterItsTypeTests)',
  SA1649:
    'StyleCop, not referenced; gated by Architecture.Tests/FileNamedAfterItsTypeTests instead',
}

// 3 or 4 digits: CA/IDE/SYSLIB/ASP use four, the VSTHRD family uses three. Requiring four made a VSTHRD rule
// impossible to document — SEVERITY_LINE below matches it on the .editorconfig side, so gating VSTHRD111 failed
// the check no matter where it was written up. It stayed hidden until the analyzer audit gated the first
// three-digit rule.
const RULE_ID = /\b([A-Z]{2,7}[0-9]{3,4})\b/g
const SEVERITY_LINE = /^\s*dotnet_diagnostic\.([A-Z]+[0-9]+)\.severity\s*=\s*(\w+)/gm
// `IDE0021`–`IDE0027` — a shorthand span, written with an en dash or a hyphen.
const RULE_RANGE = /`([A-Z]+)([0-9]{4})`\s*[–—-]\s*`([A-Z]+)([0-9]{4})`/g

/** Every rule `.editorconfig` configures explicitly: `{ configured: Set, gated: Set }`. */
function readConfiguredRules(editorconfigText) {
  const configured = new Set()
  const gated = new Set()
  for (const [, id, severity] of editorconfigText.matchAll(SEVERITY_LINE)) {
    configured.add(id)
    if (severity === 'warning' || severity === 'error') {
      gated.add(id)
    }
  }
  return { configured, gated }
}

/**
 * Rule ids a document names. `explicit` holds ids written out in full — the only ones asked to exist, since a
 * range is a shorthand rather than a claim about each member. `all` additionally expands those ranges, which is
 * what satisfies the "every gated rule is documented" direction.
 */
export function readDocumentedRules(docText) {
  const explicit = new Set(Array.from(docText.matchAll(RULE_ID), (m) => m[1]))
  const all = new Set(explicit)
  for (const [, prefix, from, endPrefix, to] of docText.matchAll(RULE_RANGE)) {
    if (prefix !== endPrefix) {
      continue
    }
    for (let n = Number(from); n <= Number(to); n++) {
      all.add(prefix + String(n).padStart(4, '0'))
    }
  }
  return { explicit, all }
}

/**
 * Drift between the enforced rule set and the documented one, as a list of human-readable failures.
 *
 * `inventoryDoc` is the document required to be complete (every gated rule appears in it); `narrativeDocs` are
 * additional documents whose rule mentions are checked for existence but which need not be exhaustive.
 */
export function findRuleDrift({ editorconfig, inventoryDoc, narrativeDocs = [] }) {
  const { configured, gated } = readConfiguredRules(editorconfig)
  const inventory = readDocumentedRules(inventoryDoc.text)
  const failures = []

  for (const id of [...gated].sort()) {
    if (!inventory.all.has(id)) {
      failures.push(
        `${id} fails the build but is not listed in ${inventoryDoc.name} — ` +
          `add it, or lower its severity in .editorconfig`,
      )
    }
  }

  for (const doc of [inventoryDoc, ...narrativeDocs]) {
    const { explicit } = readDocumentedRules(doc.text)
    for (const id of [...explicit].sort()) {
      if (!configured.has(id) && !(id in ENFORCED_ELSEWHERE)) {
        failures.push(
          `${doc.name} names ${id}, which .editorconfig does not configure — ` +
            `remove it, or record where it is enforced in ENFORCED_ELSEWHERE`,
        )
      }
    }
  }

  return failures
}
