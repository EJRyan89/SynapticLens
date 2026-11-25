// Keeps the documented check inventory honest against `scripts/check.ps1`.
//
// The failure this exists to catch is real and has happened three times, always in the same direction — a doc
// telling a contributor that a check which blocks does not. `CONTRIBUTING.md` §6 called the dead-code and
// duplication jobs "non-blocking" for as long as they had been gated at zero; the local-ci skill listed a
// three-group default set; `coding-guidelines.md` tagged InspectCode, knip and jscpd `[advisory]` while all
// three gate. Each was written when it was true and left behind by a promotion. `check-rule-tags.mjs` covers
// the same drift for analyzer *rules*; nothing covered the checks themselves.
//
// Three facts are read out of check.ps1 and nothing else is inferred: which groups exist, which run by default,
// and which can only report. That last one is the fact worth having, and it is the one prose keeps losing.
//
// The doc side is anchored rather than parsed loose — a region between `<!-- gate-inventory:start -->` and
// `<!-- gate-inventory:end -->`, so what is being checked is visible in the file being checked. Outside that
// region nothing is read except a literal `-Group x` / `-Include x`, which cannot be confused with prose the way
// a bare word like "backend" can.

/**
 * Steps that are not checks. `npm ci` installs so a group can run at all: it genuinely fails the run, but it is
 * not one of the checks the group is about, so it cannot be what makes a reporting group look like a gate.
 * Exempt by name for the same reason check-workflow-parity.mjs exempts provisioning steps by name — the
 * alternative is a rule about step *shape*, which a future step would quietly fall the wrong side of.
 */
const PROVISIONING = new Set(['npm ci', 'restore', 'dotnet tool restore'])

const GROUP_VALIDATE_SET = /\[ValidateSet\(([^)]*)\)\]\s*\r?\n\s*\[string\]\$Group/
const DEFAULT_SET = /else\s*\{\s*@\(([^)]*)\)\s*\+\s*\$Include\s*\}/
const GROUP_DISPATCH = /'([a-z]+)'\s*\{\s*(Invoke-[A-Za-z]+)\s*\}/g
const FUNCTION_HEAD = /^function\s+(Invoke-[A-Za-z]+)\s*\{/m
const STEP_NAME = /^Invoke-Step\s+'([^']+)'/

const REGION = /<!--\s*gate-inventory:start\s*-->([\s\S]*?)<!--\s*gate-inventory:end\s*-->/
const TABLE_ROW = /^\|\s*`([a-z]+)`\s*\|(.*)$/gm
const OPTION_REFERENCE = /-(?:Group|Include)\s+([a-z]+)/g

const quoted = (list) => Array.from(list.matchAll(/'([^']+)'/g), (m) => m[1])

/** The script with whole-line comments removed, so prose about `-Advisory` cannot be read as a use of it. */
function withoutComments(scriptText) {
  return scriptText
    .split(/\r?\n/)
    .filter((line) => !/^\s*#/.test(line))
    .join('\n')
}

/** Each `Invoke-Step` call in a function body, as `{ name, advisory }`. */
function readSteps(body) {
  return body
    .split(/(?=Invoke-Step\b)/)
    .filter((call) => call.startsWith('Invoke-Step'))
    .map((call) => ({
      name: STEP_NAME.exec(call)?.[1] ?? '',
      advisory: /\s-Advisory\b/.test(call),
    }))
}

/**
 * What `check.ps1` declares: `groups` in the order it validates them, `defaults` for a bare run, and `reporting`
 * for the groups where every check is advisory and so cannot fail.
 */
export function readCheckScript(scriptText) {
  const source = withoutComments(scriptText)
  const groups = quoted(GROUP_VALIDATE_SET.exec(source)?.[1] ?? '')
  const defaults = quoted(DEFAULT_SET.exec(source)?.[1] ?? '')

  const functions = new Map()
  const parts = source.split(FUNCTION_HEAD)
  for (let i = 1; i < parts.length; i += 2) {
    functions.set(parts[i], parts[i + 1])
  }

  const reporting = new Set()
  for (const [, group, functionName] of source.matchAll(GROUP_DISPATCH)) {
    const steps = readSteps(functions.get(functionName) ?? '')
    const checks = steps.filter((step) => !PROVISIONING.has(step.name))
    if (checks.length > 0 && checks.every((step) => step.advisory)) {
      reporting.add(group)
    }
  }

  return { groups, defaults, reporting }
}

/**
 * The anchored region of a document, or null when it has none. Anchors are required rather than optional: a doc
 * that loses its region would otherwise start passing by saying nothing.
 */
function readRegion(docText) {
  return REGION.exec(docText)?.[1] ?? null
}

/** Groups an inventory region states, as `name → { gating, reporting, inDefault }`. */
function readInventoryRows(regionText) {
  const rows = new Map()
  for (const [, name, rest] of regionText.matchAll(TABLE_ROW)) {
    rows.set(name, {
      gating: /gating|gated at zero/i.test(rest),
      reporting: /\breports\b/i.test(rest),
      inDefault: /default set/i.test(rest),
    })
  }
  return rows
}

/**
 * Drift between the checks `check.ps1` runs and the checks the docs describe, as human-readable failures.
 *
 * `inventoryDoc` carries the complete table and is held to all three facts. `routingDocs` must name every group
 * somewhere in their region but state no verdict — they route a symptom to a group rather than defining one.
 * `narrativeDocs` are asked only not to name a group that does not exist.
 */
export function findGateDrift({ checkScript, inventoryDoc, routingDocs = [], narrativeDocs = [] }) {
  const { groups, defaults, reporting } = readCheckScript(checkScript)
  const failures = []
  const region = readRegion(inventoryDoc.text)

  if (region === null) {
    failures.push(
      `${inventoryDoc.name} has no <!-- gate-inventory:start --> region — the check inventory has to be ` +
        `somewhere a check can find it`,
    )
    return failures
  }

  const rows = readInventoryRows(region)

  for (const group of groups) {
    const row = rows.get(group)
    if (row === undefined) {
      failures.push(
        `check.ps1 declares the \`${group}\` group; ${inventoryDoc.name} does not list it`,
      )
      continue
    }

    const shouldReport = reporting.has(group)
    if (row.gating === row.reporting) {
      failures.push(
        `${inventoryDoc.name} states no single verdict for \`${group}\` — say Gating (or Gated at zero) ` +
          `where it can fail, Reports where it cannot`,
      )
    } else if (shouldReport && row.gating) {
      failures.push(
        `${inventoryDoc.name} documents \`${group}\` as gating, but every check in it is -Advisory, ` +
          `so it only reports`,
      )
    } else if (!shouldReport && row.reporting) {
      failures.push(
        `${inventoryDoc.name} documents \`${group}\` as reporting, but a check in it can fail the run`,
      )
    }

    const shouldDefault = defaults.includes(group)
    if (shouldDefault && !row.inDefault) {
      failures.push(
        `check.ps1 runs \`${group}\` by default; ${inventoryDoc.name} does not mark it "default set"`,
      )
    } else if (!shouldDefault && row.inDefault) {
      failures.push(
        `${inventoryDoc.name} marks \`${group}\` "default set", but a bare check.ps1 run does not include it`,
      )
    }
  }

  for (const name of rows.keys()) {
    if (!groups.includes(name)) {
      failures.push(
        `${inventoryDoc.name} lists a \`${name}\` group that check.ps1 does not declare`,
      )
    }
  }

  for (const doc of routingDocs) {
    const docRegion = readRegion(doc.text)
    if (docRegion === null) {
      failures.push(`${doc.name} has no <!-- gate-inventory:start --> region`)
      continue
    }
    // A group counts as named when it is written as code — backticked, or as the option that selects it. A bare
    // word would let "backend" in a sentence stand in for a row that is not there.
    const named = new Set([
      ...Array.from(docRegion.matchAll(/`([a-z]+)`/g), (m) => m[1]),
      ...Array.from(docRegion.matchAll(OPTION_REFERENCE), (m) => m[1]),
    ])
    for (const group of groups) {
      if (!named.has(group)) {
        failures.push(`${doc.name} routes nothing to the \`${group}\` group`)
      }
    }
  }

  for (const doc of [inventoryDoc, ...routingDocs, ...narrativeDocs]) {
    for (const [, named] of doc.text.matchAll(OPTION_REFERENCE)) {
      if (!groups.includes(named)) {
        failures.push(`${doc.name} names a \`${named}\` group that check.ps1 does not declare`)
      }
    }
  }

  return failures
}
