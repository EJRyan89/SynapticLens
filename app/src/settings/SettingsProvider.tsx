import { useEffect, useRef, useState, useCallback, useMemo, type ReactNode } from 'react'
import {
  SettingsContext,
  type Settings,
  type Theme,
  type Language,
  type FieldPathNotation,
} from './settingsContext.js'
import { DEFAULT_SETTINGS } from './settingsDefaults.js'
import i18n from '../i18n/index.js'
import { reportError } from '../shared/reportError.js'
import { raiseNotice, reasonOf } from '../shared/appNotices.js'
import { applyTheme, type CustomTheme, type ThemeBase } from '../shared/themePalette.js'
import { resolveActiveTheme, updateTheme, type CustomThemeSet } from '../shared/customThemes.js'

const STORAGE_KEY = 'synapticlens.settings'
const LEGACY_THEME_KEY = 'synapticlens.theme'

function customThemeSetOf(settings: Settings): CustomThemeSet {
  return { themes: settings.common.customThemes, activeId: settings.common.activeCustomThemeId }
}

/** Store a theme set back into settings: list and pointer in one object, so neither lands without the other. */
function withCustomThemeSet(settings: Settings, next: CustomThemeSet): Settings {
  return {
    ...settings,
    common: { ...settings.common, customThemes: next.themes, activeCustomThemeId: next.activeId },
  }
}

function isObj(v: unknown): v is Record<string, unknown> {
  return v !== null && typeof v === 'object' && !Array.isArray(v)
}
function clone<T>(v: T): T {
  return isObj(v) || Array.isArray(v) ? (JSON.parse(JSON.stringify(v)) as T) : v
}

/** Deep-merge `override` onto a clone of `base`; objects merge, everything else replaces. */
function deepMerge<T>(base: T, override: unknown): T {
  if (!isObj(override)) return clone(base)
  const out = clone(base) as Record<string, unknown>
  for (const k of Object.keys(override)) {
    out[k] =
      isObj(out[k]) && isObj(override[k]) ? deepMerge(out[k], override[k]) : clone(override[k])
  }
  return out as T
}

function getPath(obj: unknown, path: string, fallback: unknown): unknown {
  const v = path.split('.').reduce<unknown>((o, k) => (isObj(o) ? o[k] : undefined), obj)
  return v === undefined ? fallback : v
}

/** Build a nested partial object from a dotted path + value, e.g. ('common.theme','dark'). */
function pathPartial(path: string, value: unknown): Record<string, unknown> {
  const keys = path.split('.')
  const root: Record<string, unknown> = {}
  let node = root
  keys.forEach((k, i) => {
    if (i === keys.length - 1) {
      node[k] = value
    } else {
      const child: Record<string, unknown> = {}
      node[k] = child
      node = child
    }
  })
  return root
}

const prefersDark = (): boolean =>
  typeof window !== 'undefined' && window.matchMedia
    ? window.matchMedia('(prefers-color-scheme: dark)').matches
    : false

const bridge = () => (typeof window !== 'undefined' ? window.synapticLens : undefined)

/**
 * What storage held, merged over the defaults — or a throw, when it was written under another version.
 *
 * The stamp is checked rather than ignored: a file from a build whose settings meant something else must not be
 * read as if it meant this one. An absent stamp is accepted, because a hand-seeded or partial file has none.
 */
function fromStored(stored: unknown): Settings {
  if (
    isObj(stored) &&
    stored.version !== undefined &&
    stored.version !== DEFAULT_SETTINGS.version
  ) {
    throw new Error(
      `the settings are version ${JSON.stringify(stored.version)} and this build reads version ${DEFAULT_SETTINGS.version}`,
    )
  }
  return deepMerge(DEFAULT_SETTINGS, stored)
}

/** What `hydrate` read, and why it fell back to the defaults when it could not. */
interface Hydrated {
  readonly settings: Settings
  /** Set when storage could not be used: the reason is raised as a notice once the provider has mounted. */
  readonly failure?: unknown
}

/** Seed settings synchronously: Electron file snapshot, else localStorage (+ legacy theme migration). */
function hydrate(): Hydrated {
  const b = bridge()
  if (b?.getSettingsSync) {
    try {
      return { settings: fromStored(b.getSettingsSync()) }
    } catch (err: unknown) {
      reportError('reading settings failed', err)
      return { settings: clone(DEFAULT_SETTINGS), failure: err }
    }
  }
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (raw) return { settings: fromStored(JSON.parse(raw)) }
    const merged = clone(DEFAULT_SETTINGS)
    const legacy = localStorage.getItem(LEGACY_THEME_KEY) // one-time fold-in of the old flat key
    if (legacy) merged.common.theme = legacy as Theme
    return { settings: merged }
  } catch (err: unknown) {
    reportError('reading settings failed', err)
    return { settings: clone(DEFAULT_SETTINGS), failure: err }
  }
}

function persist(next: Settings): void {
  const b = bridge()
  if (b?.saveSettings) {
    // Fire-and-forget: callers are setters invoked from render. A failure means the user's change is lost on
    // next launch without them being told, which is exactly the kind of silence worth a line in the console.
    b.saveSettings(next).catch((err: unknown) => reportError('saving settings failed', err))
    return
  }
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(next))
  } catch (err: unknown) {
    // The browser path: storage full, or blocked. The change holds for this session and is lost on reload.
    reportError('saving settings to browser storage failed', err)
  }
}

/** Which built-in block supplies the values a theme does not override. */
function resolveBase(theme: Theme, custom: CustomTheme): ThemeBase {
  if (theme === 'light' || theme === 'dark') return theme
  if (theme === 'custom') return custom.base
  return prefersDark() ? 'dark' : 'light'
}

/** Paint a theme onto `<html>`: the base's block, plus the user's overrides when the theme is theirs. */
function paintTheme(theme: Theme, custom: CustomTheme): void {
  if (typeof document === 'undefined') return
  applyTheme(
    document.documentElement,
    resolveBase(theme, custom),
    theme === 'custom' ? custom.overrides : null,
  )
}

/**
 * Hydrate and paint in one synchronous step, before the first render.
 *
 * The built-in themes never needed this: their values are static CSS, so setting `data-theme` in an effect
 * costs nothing visible. A custom palette is inline properties written by JavaScript, so applying it after the
 * first paint shows one frame of the *base* theme — the flash this provider's synchronous hydration exists to
 * avoid, reintroduced by the feature rather than by the loader.
 */
function hydrateAndPaint(): Hydrated {
  const hydrated = hydrate()
  const { settings } = hydrated
  paintTheme(settings.common.theme, resolveActiveTheme(customThemeSetOf(settings)))
  return hydrated
}

/** App-global settings provider. Hierarchical object persisted to a file (Electron) or localStorage. */
export function SettingsProvider({ children }: { children: ReactNode }) {
  // Read once. The failure is kept beside the settings so it can be said after mount: raising a notice during
  // render would update the notices from another component's render.
  const [initial] = useState(hydrateAndPaint)
  const [settings, setSettings] = useState<Settings>(initial.settings)

  // Under StrictMode this runs twice and raises twice; a notice is one per kind, so the second replaces the first.
  useEffect(() => {
    if (initial.failure !== undefined) raiseNotice('settingsNotRead', reasonOf(initial.failure))
  }, [initial])

  // Every change is saved from here, not from the setters: a state updater must be pure, and StrictMode runs one
  // twice, so a save made there is made twice. The comparison is by identity against what was last saved or read. A
  // flag skipping the first run would not do — StrictMode reruns a mount effect with its refs kept, and the second
  // run would save the hydrated defaults over a file the user never replaced. So a read that failed leaves storage
  // untouched until the user changes something.
  const persisted = useRef(initial.settings)
  useEffect(() => {
    if (settings === persisted.current) return
    persisted.current = settings
    persist(settings)
  }, [settings])

  const theme = settings.common.theme
  const { customThemes, activeCustomThemeId } = settings.common
  const customThemeSet = useMemo(
    () => ({ themes: customThemes, activeId: activeCustomThemeId }),
    [customThemes, activeCustomThemeId],
  )
  // Resolved once per change of list or pointer. `find` hands back the stored object itself, so the paint effect
  // below keys on a reference that only moves when the palette does.
  const customTheme = useMemo(() => resolveActiveTheme(customThemeSet), [customThemeSet])
  useEffect(() => {
    paintTheme(theme, customTheme)
  }, [theme, customTheme])

  // Follow OS changes while in 'system' mode.
  useEffect(() => {
    if (theme !== 'system' || !window.matchMedia) return
    const mq = window.matchMedia('(prefers-color-scheme: dark)')
    const handler = () => paintTheme('system', customTheme)
    mq.addEventListener('change', handler)
    return () => mq.removeEventListener('change', handler)
  }, [theme, customTheme])

  // Drive i18next from the persisted language so a reload restores the chosen locale.
  const language = settings.common.language
  useEffect(() => {
    if (i18n.language !== language) {
      // A failed switch leaves the UI in the previous language, which is confusing but survivable — worth
      // reporting, not worth throwing.
      i18n
        .changeLanguage(language)
        .catch((err: unknown) => reportError(`switching language to ${language} failed`, err))
    }
  }, [language])

  const set = useCallback((path: string, value: unknown) => {
    setSettings((prev) => deepMerge(prev, pathPartial(path, value)))
  }, [])

  // Both replace whole rather than merging: an override or a theme is removed by being absent, and deepMerge has
  // no way to express a deletion — a per-key `set` could add a colour or a palette but never take one away.
  const setCustomThemeSet = useCallback((next: CustomThemeSet) => {
    setSettings((prev) => withCustomThemeSet(prev, next))
  }, [])

  const setCustomTheme = useCallback((palette: CustomTheme) => {
    setSettings((prev) => {
      const current = customThemeSetOf(prev)
      return withCustomThemeSet(prev, updateTheme(current, resolveActiveTheme(current).id, palette))
    })
  }, [])

  const value = useMemo(
    () => ({
      settings,
      get: (path: string, fallback?: unknown) => getPath(settings, path, fallback),
      set,
      // Convenience accessors for the keys implemented today.
      theme,
      setTheme: (t: Theme) => set('common.theme', t),
      customTheme,
      setCustomTheme,
      customThemeSet,
      setCustomThemeSet,
      language,
      setLanguage: (l: Language) => set('common.language', l),
      restoreTabsOnLaunch: settings.common.restoreTabsOnLaunch,
      setRestoreTabsOnLaunch: (b: boolean) => set('common.restoreTabsOnLaunch', b),
      fieldPathNotation: settings.hl7.fieldPathNotation,
      setFieldPathNotation: (n: FieldPathNotation) => set('hl7.fieldPathNotation', n),
      // The base HL7 version of the conformance target; the applied IHE profiles are read via `get`.
      hl7StandardVersion: settings.hl7.standard.version,
    }),
    [
      settings,
      theme,
      customTheme,
      customThemeSet,
      setCustomTheme,
      setCustomThemeSet,
      language,
      set,
    ],
  )

  return <SettingsContext.Provider value={value}>{children}</SettingsContext.Provider>
}
