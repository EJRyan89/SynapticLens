// Keeps the parity group's scripts runnable on a bare runner, by refusing any import they could not resolve
// there.
//
// The parity group does no `npm ci`. A script it runs therefore sees `node_modules` on a developer machine and
// nothing at all in CI, so `import ... from 'yaml'` is green locally and `ERR_MODULE_NOT_FOUND` on the runner —
// a failure that cannot be reproduced by running the check the ordinary way, because running it the ordinary
// way is what installs the thing that hides it.
//
// **This is gated because the comment did not hold.** check-workflow-parity.mjs and check-workflow-rules.mjs
// have both carried the rule in their headers for as long as they have existed; check-workflow-rules.mjs
// records that it shipped the failure once anyway, and check-dependabot-groups.mjs shipped it again. Twice is
// the evidence that a rule stated only in prose is a rule nobody reads at the moment they are about to break
// it.
//
// The walk is transitive on purpose: both real occurrences were in a `lib/` helper rather than in the entry
// script, so checking only the three named entries would have caught neither.

import { posix } from 'node:path'

/** What a parity script may import: node's own builtins, and its own siblings. */
const isResolvableOnABareRunner = (specifier) =>
  specifier.startsWith('node:') || specifier.startsWith('./') || specifier.startsWith('../')

/**
 * The npm script the parity group runs, and so the root of the walk. Deliberately not exported: the tests
 * assert on the failure text rather than on this, so that an expectation cannot agree with a wrong value by
 * sharing it.
 */
const PARITY_NPM_SCRIPT = 'workflows:check'

/**
 * The `.mjs` files a package.json command shells out to, in order.
 * `node scripts/a.mjs && node scripts/b.mjs` yields both.
 */
export function readNodeScripts(commandLine) {
  return [...(commandLine ?? '').matchAll(/node\s+(\S+\.mjs)/g)].map((match) => match[1])
}

/**
 * Every module specifier a source file imports — static and dynamic alike. Deliberately textual: this runs in
 * the group it is checking, so it cannot import a parser to do it properly.
 */
export function readImportSpecifiers(source) {
  const stripped = source.replaceAll(/^\s*\/\/.*$/gm, '')
  const statics = [...stripped.matchAll(/\bimport\b[^'"()]*?\bfrom\s*['"]([^'"]+)['"]/g)]
  const bare = [...stripped.matchAll(/^\s*import\s+['"]([^'"]+)['"]/gm)]
  const dynamic = [...stripped.matchAll(/\bimport\s*\(\s*['"]([^'"]+)['"]\s*\)/g)]
  return [...statics, ...bare, ...dynamic].map((match) => match[1])
}

/**
 * Whether the parity group actually runs the npm script this module walks. Without it the walk could cover a
 * script nothing runs any more and report clean forever — the same silent-pass shape the rule exists to stop.
 */
function parityRunsTheScript(checkScript) {
  const body = /function\s+Invoke-Parity\s*\{([\s\S]*?)\n\}/.exec(checkScript ?? '')
  return body !== null && body[1].includes(`npm run ${PARITY_NPM_SCRIPT}`)
}

/**
 * Imports the parity group's scripts could not resolve on a runner, as human-readable failures.
 * `readFile` takes a path relative to `app/` and returns its source, or null when it is not there.
 */
export function findParityImportViolations(input) {
  const { checkScript, packageJson, readFile } = input
  const failures = []

  if (!parityRunsTheScript(checkScript)) {
    failures.push(
      `the parity group no longer runs \`npm run ${PARITY_NPM_SCRIPT}\`, so this check is walking the ` +
        'wrong scripts — point it at whatever the group runs now',
    )
    return failures
  }

  const entries = readNodeScripts(packageJson?.scripts?.[PARITY_NPM_SCRIPT])
  if (entries.length === 0) {
    failures.push(`\`${PARITY_NPM_SCRIPT}\` runs no .mjs scripts, so there is nothing to check`)
    return failures
  }

  const seen = new Set()
  const queue = [...entries]
  while (queue.length > 0) {
    const path = posix.normalize(queue.shift())
    if (seen.has(path)) {
      continue
    }
    seen.add(path)

    const source = readFile(path)
    if (source === null) {
      failures.push(`${path} is run by ${PARITY_NPM_SCRIPT} but is not there`)
      continue
    }

    for (const specifier of readImportSpecifiers(source)) {
      if (!isResolvableOnABareRunner(specifier)) {
        failures.push(
          `${path} imports '${specifier}', which the parity group cannot resolve — it runs with no ` +
            '`npm ci`, so only node: builtins and relative paths are available',
        )
        continue
      }
      if (!specifier.startsWith('node:')) {
        queue.push(posix.join(posix.dirname(path), specifier))
      }
    }
  }

  return failures
}
