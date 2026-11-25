import { HEX, THEME_TOKENS } from './themeContrast.js'

/**
 * A custom palette is a **patch over a built-in**, not a palette of its own.
 *
 * The base supplies every token; `overrides` replaces the ones the user has chosen. That is what lets someone
 * change one colour without making eighteen decisions, and it is what makes "reset this token" mean something
 * — an absent key is not a colour, it is a deferral to the base.
 *
 * It also keeps the built-ins the only complete palettes in the app, so the build-time gate over `index.css`
 * remains the guarantee for everything a user has not deliberately overridden.
 */
export type ThemeBase = 'light' | 'dark'

export interface CustomTheme {
  base: ThemeBase
  overrides: Record<string, string>
}

export const DEFAULT_CUSTOM_THEME: CustomTheme = { base: 'dark', overrides: {} }

/**
 * Read a base palette's declared values, whatever theme is currently applied.
 *
 * The values live in `index.css` and are not duplicated here — a second copy would drift, and the gate only
 * protects the copy the browser actually paints. The token blocks are attribute selectors, so a element
 * carrying `data-theme="light"` resolves the light palette even while the document is dark; the probe is
 * attached, read and removed within the call.
 *
 * Returns an empty map where there is no layout engine to resolve custom properties (jsdom), which is why the
 * panel takes its palette as an argument rather than calling this itself.
 */
export function readBasePalette(base: ThemeBase): Map<string, string> {
  const values = new Map<string, string>()
  if (typeof document === 'undefined') return values

  const probe = document.createElement('div')
  probe.setAttribute('data-theme', base)
  probe.style.display = 'none'
  document.body.appendChild(probe)
  try {
    const computed = getComputedStyle(probe)
    for (const token of THEME_TOKENS) {
      const value = computed.getPropertyValue(`--${token}`).trim()
      if (value) values.set(token, value)
    }
  } finally {
    probe.remove()
  }
  return values
}

/** The palette actually painted: the base's values with the user's overrides on top. */
export function mergePalette(
  basePalette: ReadonlyMap<string, string>,
  overrides: Readonly<Record<string, string>>,
): Map<string, string> {
  const merged = new Map(basePalette)
  for (const [token, value] of Object.entries(overrides)) {
    if (isThemeToken(token) && HEX.test(value)) merged.set(token, value)
  }
  return merged
}

function isThemeToken(name: string): boolean {
  return THEME_TOKENS.includes(name)
}

/**
 * Paint a theme onto the document.
 *
 * `data-theme` selects the base's block and the overrides go on as inline custom properties, which win over it.
 * Nothing in `index.css` changes and no utility is rewritten: `@theme inline` maps every colour utility to
 * `var(--token)`, so replacing the variable retints the whole app — including `shared/ui`, the syntax palette
 * and anything added later.
 *
 * **Clearing matters as much as setting.** Inline properties outlive a switch back to a built-in theme unless
 * they are removed, which would leave a "Light" theme wearing half of somebody's custom one.
 */
export function applyTheme(
  root: HTMLElement,
  resolved: ThemeBase,
  overrides: Readonly<Record<string, string>> | null,
): void {
  root.setAttribute('data-theme', resolved)

  for (const token of THEME_TOKENS) root.style.removeProperty(`--${token}`)
  if (!overrides) return

  for (const [token, value] of Object.entries(overrides)) {
    if (isThemeToken(token) && HEX.test(value)) root.style.setProperty(`--${token}`, value)
  }
}

/**
 * What an exported theme file contains. Versioned for the same reason the settings blob is.
 *
 * `name` is optional and did not bump the version: a reader that does not know it ignores it and still gets the
 * palette right, and the version exists for a change an older reader would *misread*.
 */
export interface ThemeFile {
  synapticLensTheme: number
  name?: string
  base: ThemeBase
  overrides: Record<string, string>
}

export const THEME_FILE_VERSION = 1

/** The longest name an import accepts. A name becomes a list label and a suggested file name. */
export const MAX_THEME_NAME_LENGTH = 80

export function toThemeFile(theme: CustomTheme, name: string): ThemeFile {
  return {
    synapticLensTheme: THEME_FILE_VERSION,
    ...(name ? { name } : {}),
    base: theme.base,
    overrides: { ...theme.overrides },
  }
}

/**
 * What an import made of a file, including what it refused.
 *
 * Rejections are returned rather than dropped: a file that silently loses half its colours looks like a file
 * that was written badly, and the person who can fix it is the one holding it.
 */
export interface ThemeImport {
  theme: CustomTheme | null
  /** The file's own name for the palette, or null when it has none the importer accepts. */
  name: string | null
  rejected: string[]
}

/**
 * Parse an exported theme. **Untrusted input** — a file from anywhere, so `THEME_TOKENS` is the allow-list and
 * `HEX` the value grammar, and anything else is named in `rejected` rather than applied.
 */
export function parseThemeFile(text: string): ThemeImport {
  const rejected: string[] = []
  let raw: unknown
  try {
    raw = JSON.parse(text)
  } catch {
    return { theme: null, name: null, rejected: ['notJson'] }
  }
  if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) {
    return { theme: null, name: null, rejected: ['notAThemeFile'] }
  }

  const record = raw as Record<string, unknown>
  const base: ThemeBase = record.base === 'light' || record.base === 'dark' ? record.base : 'dark'
  if (record.base !== 'light' && record.base !== 'dark') rejected.push('base')

  let name: string | null = null
  if (typeof record.name === 'string' && record.name.length <= MAX_THEME_NAME_LENGTH) {
    name = record.name
  } else if (record.name !== undefined) {
    rejected.push('name')
  }

  const source = record.overrides
  if (typeof source !== 'object' || source === null || Array.isArray(source)) {
    return { theme: null, name: null, rejected: [...rejected, 'overrides'] }
  }

  const overrides: Record<string, string> = {}
  for (const [token, value] of Object.entries(source as Record<string, unknown>)) {
    if (!isThemeToken(token) || typeof value !== 'string' || !HEX.test(value)) {
      rejected.push(token)
      continue
    }
    overrides[token] = value.toLowerCase()
  }

  return { theme: { base, overrides }, name, rejected }
}
