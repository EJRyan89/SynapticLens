// Static i18n key check, in both directions: every key a `t('…')` call names exists in the English catalogue,
// and every key the catalogue defines is reached by something. Fails the build (exit 1) on either.
//
// Dynamic keys (template literals, e.g. t(`types.${x}.name`)) can't be resolved statically, so each must be
// accompanied by an annotation listing its concrete expansions — `// i18n-keys: a b c` or `{/* i18n-keys: a b c */}`.
// The annotation must **match the key's shape**: one anywhere in the file no longer vouches for every dynamic key
// in it, which is how four live keys and a whole undeclared call site went unnoticed until the reverse direction
// found them.
//
// Run via `npm run i18n:check`. Regex-based (not a full AST), which is sufficient for this codebase's uniform
// `t('key')` / useTranslation('ns') usage; keep t() calls literal-first so they stay checkable. The rules live in
// `lib/i18n-keys.mjs` and are unit-tested there; this file only finds the files and prints the verdict.
import { readFileSync, readdirSync } from 'node:fs'
import { join, dirname, basename, relative } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findI18nKeyDrift, flattenCatalogue } from './lib/i18n-keys.mjs'

const here = dirname(fileURLToPath(import.meta.url))
const appDir = join(here, '..')
const srcDir = join(appDir, 'src')
// The smoke suite reads the catalogues directly through `label(ns, key)`, so a key only a selector names is
// reached — and would read as dead if this scanned the renderer alone.
const smokeDir = join(appDir, 'smoke')
const localeDir = join(srcDir, 'i18n', 'locales', 'en')

const catalogues = {}
for (const file of readdirSync(localeDir).filter((f) => f.endsWith('.json'))) {
  catalogues[basename(file, '.json')] = JSON.parse(readFileSync(join(localeDir, file), 'utf8'))
}

// `i18n` holds the catalogues themselves; `__tests__` and `test` hold fixtures whose invented keys would vouch
// for catalogue entries nothing renders.
const SKIP = ['__tests__', 'test', 'i18n', 'node_modules', 'test-results', 'playwright-report']

function sources(dir, acc) {
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (SKIP.includes(entry.name)) {
      continue
    }
    const full = join(dir, entry.name)
    if (entry.isDirectory()) {
      sources(full, acc)
    } else if (/\.(js|jsx|ts|tsx|mjs)$/.test(entry.name) && !entry.name.endsWith('.d.ts')) {
      acc.push({ path: relative(appDir, full), text: readFileSync(full, 'utf8') })
    }
  }
  return acc
}

const { missing, undeclared, unreached } = findI18nKeyDrift({
  catalogues,
  sources: sources(smokeDir, sources(srcDir, [])),
})

const failures = [...missing, ...undeclared, ...unreached]
if (failures.length > 0) {
  console.error(`i18n key check FAILED (${failures.length}):`)
  for (const failure of failures) {
    console.error(`  ✗ ${failure}`)
  }
  process.exit(1)
}

// Counted through the same flattener the check itself uses, so the number reported is the number judged rather
// than a figure that can quietly stop describing the catalogue.
const defined = Object.values(catalogues).reduce(
  (total, catalogue) => total + flattenCatalogue(catalogue).size,
  0,
)
console.log(
  `i18n key check passed — every t() key resolves against the en catalog, and all ${defined} catalog keys are reached.`,
)
