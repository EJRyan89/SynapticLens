import fs from 'node:fs'
import path from 'node:path'

const LOCALES = path.resolve(import.meta.dirname, '..', '..', 'src', 'i18n', 'locales', 'en')
const catalogs = new Map<string, unknown>()

/**
 * A user-facing string, read from the app's own English catalog.
 *
 * Selectors here match on accessible names, and those names come from i18n — so the suite reads the same catalog
 * the app renders from instead of duplicating English strings. That matters for the failure mode: a renamed or
 * moved key throws here with the key in the message, rather than silently matching nothing and timing out with
 * "locator resolved to 0 elements".
 *
 * Read with `fs` rather than `import`ed so the suite depends on no JSON-module loader behaviour.
 */
export function label(
  namespace: string,
  keyPath: string,
  vars: Record<string, string | number> = {},
): string {
  if (!catalogs.has(namespace)) {
    catalogs.set(
      namespace,
      JSON.parse(fs.readFileSync(path.join(LOCALES, `${namespace}.json`), 'utf8')),
    )
  }

  let node: unknown = catalogs.get(namespace)
  for (const key of keyPath.split('.')) {
    node = (node as Record<string, unknown> | undefined)?.[key]
  }

  if (typeof node !== 'string') {
    throw new Error(
      `No string at ${namespace}:${keyPath}. The catalog moved — update the selector rather than hardcoding the text.`,
    )
  }

  return Object.entries(vars).reduce(
    (text, [key, value]) => text.replaceAll(`{{${key}}}`, String(value)),
    node,
  )
}
