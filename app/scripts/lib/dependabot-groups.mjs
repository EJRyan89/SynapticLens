// Keeps every npm package's Dependabot lane independent of how Dependabot resolves a contested one.
//
// **Two mechanisms have each put a package in the wrong lane, and there is a rule for each.**
//   1. *Precedence.* `eslint` — unscoped, matching the first pattern of the first group — landed in the
//      `dependency-type: development` catch-all (2026-08-24), as did `@types/react-dom` (2026-08-27). So being named
//      first does not win. The rule is that **exactly one group may claim a dependency**, which makes the
//      question of who wins unreachable.
//   2. *Glob semantics.* `@vitest/*` did not claim `@vitest/coverage-v8` (2026-08-22), splitting it from `vitest`.
//      The rule is that a scoped name may not rest on a wildcard.
//
// **It deliberately does NOT model how Dependabot resolves either one.** A local simulation of first-match
// assignment predicted the wrong lane, which is why re-running one proves nothing — and the previous version of
// this file then modelled precedence anyway, in `resolvedGroup`, which is how the assumption `eslint` disproved
// sat behind a green gate. A gate that resolves an ambiguity is modelling; a gate that forbids the ambiguity
// is not.
//
// **No dependency, deliberately**: this runs in the `parity` group, which does no `npm ci`, so an import would
// resolve on a developer machine and fail on a bare runner. The reader understands one shape — two-space
// indent, entries under `updates:`, groups two levels below, `patterns` as a flow sequence — and **throws on
// anything it cannot place**.
//
// Pure otherwise: every filesystem fact arrives as data, so the rules are unit-tested without a fixture tree.

/**
 * Packages that must land in one pull request or they can merge mismatched. Both are a tool and its own
 * first-party plugin, versioned in lockstep by their publisher, and both pair an unscoped name with a scoped
 * one — which is precisely the split `vitest` and `@vitest/coverage-v8` showed on 2026-08-22.
 *
 * **A pair owes two things, and one group is only the first.** It also has to declare one range, because a
 * group governs what Dependabot raises and nothing else: whoever resolves the tree next is answering to the
 * ranges, and two that differ admit a resolution where one half is older than the other. That is invisible
 * while the wider range happens to resolve to the same version as the narrower one, which is exactly how
 * `playwright` sat at `^1.56.1` against `@playwright/test`'s `^1.63.0` with every gate green.
 */
const LOCKSTEP_PAIRS = [
  ['vitest', '@vitest/coverage-v8'],
  ['playwright', '@playwright/test'],
]

/** Dependabot's two dependency-type values, mapped to the package.json key each one reads. */
const DEPENDENCY_TYPES = {
  production: 'dependencies',
  development: 'devDependencies',
}

const isScoped = (name) => name.startsWith('@')
const isWildcard = (pattern) => pattern.includes('*')

/** A line's indent, or null when the line is blank or a whole-line comment and so has nothing to place. */
function contentIndent(line) {
  if (!line.trim() || line.trim().startsWith('#')) {
    return null
  }
  return line.length - line.trimStart().length
}

const unquote = (value) => value.replace(/^["']/, '').replace(/["']$/, '')

/** Splits `key: value`, or returns null when the line carries no key. */
function splitKey(text) {
  const at = text.indexOf(':')
  if (at < 0) {
    return null
  }
  return { key: text.slice(0, at).trim(), value: unquote(text.slice(at + 1).trim()) }
}

/** A flow sequence — `["a", "b"]` — as its members. Throws when the value is any other shape. */
function readFlowSequence(text, lineNumber) {
  const open = text.indexOf('[')
  const close = text.lastIndexOf(']')
  if (open < 0 || close < open) {
    throw new Error(`line ${lineNumber}: patterns must be a flow sequence, got ${text}`)
  }
  return text
    .slice(open + 1, close)
    .split(',')
    .map((member) => unquote(member.trim()))
    .filter((member) => member.length > 0)
}

const bracketsBalanced = (text) =>
  (text.match(/\[/g) ?? []).length > 0 &&
  (text.match(/\[/g) ?? []).length === (text.match(/\]/g) ?? []).length

/**
 * Every `updates:` entry, each as `{ ecosystem, directory, groups }`. Asserts the indentation it expects
 * rather than tolerating variation: a reader that quietly mis-placed a group would turn every rule below into
 * a pass, which is the failure this whole file exists to prevent.
 */
function readUpdateEntries(configText) {
  const entries = []
  let section = null
  let entry = null
  let inGroups = false
  let group = null
  let pending = null

  for (const [index, line] of configText.split(/\r?\n/).entries()) {
    const lineNumber = index + 1
    const indent = contentIndent(line)
    if (indent === null) {
      continue
    }
    const body = line.trim()

    if (pending !== null) {
      // `patterns:` carrying nothing on its own line is how the real config writes a long list, with the
      // sequence beginning underneath. A `-` there would be a block sequence, which this reader does not
      // support and will not quietly read as empty.
      if (pending === '' && !body.startsWith('[')) {
        throw new Error(`line ${lineNumber}: patterns must be a flow sequence, got ${body}`)
      }
      pending = `${pending} ${body}`.trim()
      if (bracketsBalanced(pending)) {
        group.patterns = readFlowSequence(pending, lineNumber)
        pending = null
      }
      continue
    }

    if (indent === 0) {
      section = body.replace(/:.*$/, '')
      entry = null
      inGroups = false
      group = null
      continue
    }

    if (section !== 'updates') {
      continue
    }

    if (indent === 2) {
      if (!body.startsWith('- ')) {
        throw new Error(`line ${lineNumber}: expected an updates entry, got ${body}`)
      }
      entry = { ecosystem: undefined, directory: undefined, groups: [] }
      entries.push(entry)
      inGroups = false
      group = null
      const first = splitKey(body.slice(2))
      if (first !== null && first.key === 'package-ecosystem') {
        entry.ecosystem = first.value
      }
      continue
    }

    if (entry === null) {
      throw new Error(`line ${lineNumber}: content before any updates entry: ${body}`)
    }

    if (indent === 4) {
      inGroups = body === 'groups:'
      group = null
      const pair = splitKey(body)
      if (pair !== null && pair.key === 'package-ecosystem') {
        entry.ecosystem = pair.value
      }
      if (pair !== null && pair.key === 'directory') {
        entry.directory = pair.value
      }
      continue
    }

    if (!inGroups) {
      continue
    }

    if (indent === 6) {
      if (!body.endsWith(':')) {
        throw new Error(`line ${lineNumber}: expected a group name, got ${body}`)
      }
      group = { name: body.slice(0, -1), patterns: [], dependencyType: undefined }
      entry.groups.push(group)
      continue
    }

    if (indent === 8 && group !== null) {
      const pair = splitKey(body)
      if (pair === null) {
        throw new Error(`line ${lineNumber}: expected a group setting, got ${body}`)
      }
      if (pair.key === 'dependency-type') {
        group.dependencyType = pair.value
      }
      if (pair.key === 'patterns') {
        if (pair.value !== '' && bracketsBalanced(pair.value)) {
          group.patterns = readFlowSequence(pair.value, lineNumber)
        } else {
          pending = pair.value
        }
      }
      continue
    }

    throw new Error(`line ${lineNumber}: cannot place ${body}`)
  }

  if (pending !== null) {
    throw new Error('patterns sequence is never closed')
  }
  return entries
}

/**
 * The npm groups for one directory, in the order the file declares them.
 * Returns `{ groups, errors }`; `groups` is empty when the ecosystem entry is missing or unreadable.
 */
export function readNpmGroups(configText, directory) {
  let entries
  try {
    entries = readUpdateEntries(configText)
  } catch (error) {
    return { groups: [], errors: [`.github/dependabot.yml could not be read — ${error.message}`] }
  }

  const entry = entries.find(
    (candidate) => candidate.ecosystem === 'npm' && candidate.directory === directory,
  )
  if (entry === undefined) {
    return { groups: [], errors: [`no npm ecosystem entry for ${directory}`] }
  }
  return { groups: entry.groups, errors: [] }
}

/**
 * Every dependency the manifest declares, as `{ name, type, range }` where type is Dependabot's vocabulary and
 * range is the version range exactly as written.
 */
export function readDependencies(packageJson) {
  return Object.entries(DEPENDENCY_TYPES).flatMap(([type, key]) =>
    Object.entries(packageJson?.[key] ?? {}).map(([name, range]) => ({ name, type, range })),
  )
}

/**
 * A pattern as a whole-string matcher. Only `*` is treated as a metacharacter; everything else — the `@` and
 * `/` of a scope, the `.` in `pdfjs-dist` — is matched literally.
 */
function matchesPattern(pattern, name) {
  const source = pattern
    .split('*')
    .map((part) => part.replaceAll(/[.*+?^${}()|[\]\\]/g, String.raw`\$&`))
    .join('.*')
  return new RegExp(`^${source}$`).test(name)
}

/**
 * How each mechanism in the config would claim one dependency. `dependency-type` and `patterns` are ANDed by
 * Dependabot when a group carries both, so a type mismatch disqualifies a pattern hit too.
 */
function claimsFor(groups, dependency) {
  const typeMatches = (group) =>
    group.dependencyType === undefined || group.dependencyType === dependency.type
  const claims = { exact: [], wildcard: [], type: [] }
  for (const group of groups) {
    if (!typeMatches(group)) {
      continue
    }
    if (group.patterns.includes(dependency.name)) {
      claims.exact.push(group.name)
    } else if (group.patterns.some((p) => isWildcard(p) && matchesPattern(p, dependency.name))) {
      claims.wildcard.push(group.name)
    } else if (group.patterns.length === 0 && group.dependencyType !== undefined) {
      claims.type.push(group.name)
    }
  }
  return claims
}

/**
 * The group a dependency lands in without relying on a wildcard, or undefined when nothing decides it.
 *
 * **Ambiguity resolves to undefined rather than to a first choice.** Returning
 * `claims.exact[0] ?? claims.type[0]` would encode a precedence — an exact name beats a `dependency-type`
 * claim — that `eslint` disproved on 2026-08-24: named by the first pattern of the first group, landed in the
 * `dependency-type` catch-all. A function that picks a winner is modelling the tool; the rule above forbids the
 * ambiguity instead, so by the time this is reached there is at most one claim to return.
 */
function resolvedGroup(claims) {
  if (claims.exact.length === 1) {
    return claims.exact[0]
  }
  if (claims.exact.length === 0 && claims.type.length === 1) {
    return claims.type[0]
  }
  return undefined
}

/**
 * Drift between what the Dependabot config guarantees and what it only appears to, as readable failures.
 * `lockstepPairs` is injectable so the rules can be exercised without restating the shipped list.
 */
export function findDependabotGroupDrift(input) {
  const { configText, packageJson, directory = '/app', lockstepPairs = LOCKSTEP_PAIRS } = input
  const { groups, errors } = readNpmGroups(configText, directory)
  if (errors.length > 0) {
    return errors
  }

  const failures = []
  const dependencies = readDependencies(packageJson)
  const declaredNames = new Set(dependencies.map((dependency) => dependency.name))
  const rangeByName = new Map(dependencies.map((dependency) => [dependency.name, dependency.range]))
  const claimsByName = new Map()

  for (const dependency of dependencies) {
    const claims = claimsFor(groups, dependency)
    claimsByName.set(dependency.name, claims)

    // The rule that makes the lane independent of Dependabot's precedence, whatever it turns out to be:
    // exactly one group may claim a dependency, by any mechanism. Reported before anything else and short of
    // the checks below, because a second claim is the root cause and a wildcard or missing name reported
    // beside it would be a symptom competing with it for attention.
    const claimingGroups = [...new Set([...claims.exact, ...claims.wildcard, ...claims.type])]

    if (claimingGroups.length > 1) {
      failures.push(
        `${dependency.name} is claimed by ${claimingGroups.length} groups ` +
          `(${claimingGroups.join(', ')}), so its lane depends on group order rather than on the name`,
      )
      continue
    }

    if (claimingGroups.length === 0) {
      failures.push(`${dependency.name} is claimed by no group at all, so it is raised on its own`)
      continue
    }

    // Scoped names only: a scoped wildcard has been observed not to claim one (2026-08-22), so a lane resting on
    // one is not a lane. An unscoped wildcard is left alone — nothing has ever suggested it mismatches.
    if (isScoped(dependency.name) && claims.exact.length === 0 && claims.wildcard.length > 0) {
      failures.push(
        `${dependency.name} is claimed only by a wildcard, in group ${claims.wildcard[0]}. A scoped ` +
          'package must be named exactly — `@vitest/*` did not match `@vitest/coverage-v8`',
      )
    }
  }

  for (const group of groups) {
    for (const pattern of group.patterns) {
      if (!isWildcard(pattern) && !declaredNames.has(pattern)) {
        failures.push(
          `group ${group.name} names ${pattern}, which app/package.json does not depend on`,
        )
      }
    }
  }

  for (const [first, second] of lockstepPairs) {
    if (!declaredNames.has(first) || !declaredNames.has(second)) {
      continue
    }
    const firstGroup = resolvedGroup(claimsByName.get(first))
    const secondGroup = resolvedGroup(claimsByName.get(second))
    if (firstGroup !== secondGroup) {
      failures.push(
        `lockstep pair ${first} / ${second} resolves to ${firstGroup ?? 'no group'} and ` +
          `${secondGroup ?? 'no group'}; raised separately they can merge mismatched`,
      )
    }

    // Reported independently of the group above rather than instead of it: sharing a group and sharing a
    // range are two different guarantees, and a pair can hold either one while breaking the other.
    const firstRange = rangeByName.get(first)
    const secondRange = rangeByName.get(second)
    if (firstRange !== secondRange) {
      failures.push(
        `lockstep pair ${first} / ${second} declares ${firstRange} and ${secondRange}; one group raises ` +
          'them together, but two ranges admit a resolution where one half is older than the other',
      )
    }
  }

  return failures
}
