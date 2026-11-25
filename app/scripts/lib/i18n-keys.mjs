// Holds the en catalogue and the code that reads it to each other, in both directions.
//
// The forward direction — every key a `t()` call names exists — has been gated since the framework landed. The
// reverse direction is new, and the reason it exists is that a dead key is invisible: `validation:target.effective`
// shipped with the target picker's rebuild through a green gate, and nothing would ever have reported it.
//
// **Inverting the check also exposed a hole in the forward one**, which is the more valuable half. The old rule
// was `if (annotated.length === 0)`, collected per *file* — so one `i18n-keys:` annotation anywhere in a file
// silenced every dynamic key in it. `Landing.tsx` annotates `types.Simulator.*` and `types.Receiver.*`, and that
// single annotation also covered the `types.${wt.type}` loop rendering all four workspace types *and* an
// unrelated `t(`landing.actions.${action.labelKey}`)` further down with no annotation at all. Deleting
// `common:types.Generator.name` passed the gate and rendered a raw key on the landing page.
//
// So an annotation now binds to a call site by **shape**: a dynamic key's template becomes a pattern with each
// `${…}` widened to `.*`, and at least one annotated key must match it. Shape rather than position, because
// position would have meant moving every annotation in the repo to satisfy a rule about where comments sit.
//
// **Pure, with no `fs`.** Catalogues and sources arrive as data, so the rules are unit-tested without a fixture
// tree — the same arrangement as lib/gate-inventory.mjs, lib/ai-config.mjs and lib/dependabot-groups.mjs.
// `check-i18n.mjs` is the only part that touches the disk.

/** i18next resolves `t('x', { count })` to `x_one` / `x_other` / …, so a catalogue plural is reached by its base. */
const PLURAL_SUFFIXES = ['_one', '_other', '_zero', '_two', '_few', '_many']

const LITERAL_T_CALL = /\bt\(\s*['"]([^'"]+)['"]/g
const DYNAMIC_T_CALL = /\bt\(\s*`([^`]*)`/g
const ANNOTATION = /i18n-keys:\s*([^\n*}]+)/g
const NAMESPACE_BINDING = /useTranslation\(\s*['"]([^'"]+)['"]/
// The smoke suite reads the catalogues directly rather than through i18next, naming the namespace per call.
const LITERAL_LABEL_CALL = /\blabel\(\s*['"]([^'"]+)['"]\s*,\s*['"]([^'"]+)['"]/g
const DYNAMIC_LABEL_CALL = /\blabel\(\s*['"]([^'"]+)['"]\s*,\s*`([^`]*)`/g
// Deliberately loose: any dotted token in quotes or backticks. See `reachedByLiteral` for why that is enough.
const ANY_STRING_LITERAL = /['"`]([A-Za-z0-9_.-]+)['"`]/g

const escapeForPattern = (text) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')

/**
 * Every dotted key a catalogue defines.
 */
export function flattenCatalogue(catalogue, prefix = '', into = new Set()) {
  for (const [name, value] of Object.entries(catalogue)) {
    const key = prefix ? `${prefix}.${name}` : name
    if (value && typeof value === 'object') {
      flattenCatalogue(value, key, into)
    } else {
      into.add(key)
    }
  }
  return into
}

/**
 * The pattern a dynamic key's template can produce, with every interpolation widened to `.*`.
 *
 * `types.${wt.type}.name` becomes `^types\..*\.name$`, which the existing Simulator/Receiver annotations satisfy;
 * `landing.actions.${action.labelKey}` becomes `^landing\.actions\..*$`, which nothing satisfies. Anchored at both
 * ends so a declaration for a different key family cannot vouch for this one.
 */
export function shapeOf(template) {
  const widened = template
    .split(/\$\{[^}]*\}/)
    .map(escapeForPattern)
    .join('.*')
  return new RegExp(`^${widened}$`)
}

/** Splits `ns:key` into its parts, falling back to the file's bound namespace. */
function qualify(raw, fallbackNamespace) {
  const marker = raw.indexOf(':')
  return marker === -1
    ? { namespace: fallbackNamespace, key: raw }
    : { namespace: raw.slice(0, marker), key: raw.slice(marker + 1) }
}

/**
 * What one source file says about i18n keys: which it names outright, which it declares for a dynamic call, and
 * which dynamic calls it makes.
 *
 * The bound namespace is the file's first `useTranslation('ns')`, matching how the gate has always resolved an
 * unprefixed key. A file binding two namespaces resolves unprefixed keys against the first; the explicit `ns:key`
 * form is how the second is reached, and is what those files already use.
 */
export function readKeyUse(text, { defaultNamespace = 'common' } = {}) {
  const bound = text.match(NAMESPACE_BINDING)?.[1] ?? defaultNamespace

  const annotated = []
  for (const match of text.matchAll(ANNOTATION)) {
    annotated.push(...match[1].trim().split(/\s+/).filter(Boolean))
  }

  const named = []
  for (const match of text.matchAll(LITERAL_T_CALL)) {
    named.push(qualify(match[1], bound))
  }
  for (const [, namespace, key] of text.matchAll(LITERAL_LABEL_CALL)) {
    named.push({ namespace, key })
  }

  const dynamic = []
  for (const match of text.matchAll(DYNAMIC_T_CALL)) {
    if (match[1].includes('${')) {
      dynamic.push({ namespace: bound, template: match[1] })
    } else {
      named.push(qualify(match[1], bound))
    }
  }
  for (const [, namespace, template] of text.matchAll(DYNAMIC_LABEL_CALL)) {
    if (template.includes('${')) {
      dynamic.push({ namespace, template })
    } else {
      named.push({ namespace, key: template })
    }
  }

  return {
    boundNamespace: bound,
    annotated: annotated.map((raw) => qualify(raw, bound)),
    named,
    dynamic,
  }
}

/** Whether a catalogue key, or the base of its plural form, is in a set of reached keys. */
function reached(namespace, key, reachedKeys) {
  if (reachedKeys.has(`${namespace}:${key}`)) return true
  for (const suffix of PLURAL_SUFFIXES) {
    if (key.endsWith(suffix) && reachedKeys.has(`${namespace}:${key.slice(0, -suffix.length)}`)) {
      return true
    }
  }
  return false
}

/**
 * Whether a bare string literal somewhere in the sources spells this key.
 *
 * The relaxation that keeps the reverse direction honest about keys reached through an indirection no regex can
 * follow — `t(cond ? 'substitutions.cyclePlaceholder' : 'substitutions.valuePlaceholder')`, or a key carried as
 * data like `titleKey: 'landing.sections.recentSets'`. It costs a little precision: a coincidental literal could
 * vouch for a key nothing renders. Catalogue keys are dotted and specific enough that this has no realistic
 * collision, and the alternative is an allow-list of six entries that each say "reached, but not like that".
 */
function reachedByLiteral(key, literals) {
  if (literals.has(key)) return true
  for (const suffix of PLURAL_SUFFIXES) {
    if (key.endsWith(suffix) && literals.has(key.slice(0, -suffix.length))) return true
  }
  return false
}

/**
 * Both directions, over the whole tree.
 *
 * @param catalogues  namespace → parsed en catalogue.
 * @param sources     `{ path, text }` for every scanned source file, renderer and smoke suite alike. The smoke
 *                    suite must be included: it reads the catalogues through `label(ns, key)`, so a key only a
 *                    selector names would otherwise read as dead.
 */
export function findI18nKeyDrift({ catalogues, sources }) {
  const defined = {}
  for (const [namespace, catalogue] of Object.entries(catalogues)) {
    defined[namespace] = flattenCatalogue(catalogue)
  }

  const missing = []
  const undeclared = []
  const reachedKeys = new Set()
  const literals = new Set()

  for (const { path, text } of sources) {
    const use = readKeyUse(text)

    for (const match of text.matchAll(ANY_STRING_LITERAL)) {
      literals.add(match[1])
    }

    for (const { namespace, key } of [...use.named, ...use.annotated]) {
      reachedKeys.add(`${namespace}:${key}`)
      if (!defined[namespace]) {
        missing.push(`${path}: unknown namespace "${namespace}" for key "${key}"`)
        continue
      }
      // Existence is judged against the catalogue, plural-aware, exactly as it always was: `t('errors', {count})`
      // names `errors` and the catalogue holds `errors_one`/`errors_other`.
      const known =
        defined[namespace].has(key) ||
        PLURAL_SUFFIXES.some((suffix) => defined[namespace].has(key + suffix))
      if (!known) {
        missing.push(`${path}: missing key "${namespace}:${key}"`)
      }
    }

    for (const { namespace, template } of use.dynamic) {
      const shape = shapeOf(template)
      const declares = use.annotated.some(
        (candidate) => candidate.namespace === namespace && shape.test(candidate.key),
      )
      if (!declares) {
        undeclared.push(
          `${path}: dynamic key \`${template}\` has no "i18n-keys:" annotation matching it — ` +
            `declare its concrete expansions`,
        )
      }
    }
  }

  const unreached = []
  for (const [namespace, keys] of Object.entries(defined)) {
    for (const key of [...keys].sort()) {
      if (reached(namespace, key, reachedKeys)) continue
      if (reachedByLiteral(key, literals)) continue
      unreached.push(
        `${namespace}:${key} is defined but nothing reaches it — use it, declare it in an ` +
          `"i18n-keys:" annotation, or delete it`,
      )
    }
  }

  return { missing, undeclared, unreached }
}
