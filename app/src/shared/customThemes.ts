import { DEFAULT_CUSTOM_THEME, type CustomTheme } from './themePalette.js'

/** A custom palette the user keeps: the `{ base, overrides }` patch, plus what identifies it in their list. */
export interface NamedCustomTheme extends CustomTheme {
  id: string
  /** User-editable. Empty means unnamed, and renders as the translated "Untitled" rather than storing prose. */
  name: string
}

/**
 * The user's custom palettes and the one `Custom` paints.
 *
 * **One pointer, deliberately.** The theme selected in the editor *is* the theme the app wears when the theme is
 * `custom`, so there is no state in which someone edits a palette the app would never show. The General tab's
 * picker stays `Light / Dark / System / Custom` for the same reason: listing every palette there would make
 * choosing what to wear and choosing what to edit two selections that can disagree.
 *
 * **An array, deliberately.** The settings provider's `deepMerge` replaces arrays whole and merges objects key by
 * key, so a map keyed by id could never persist a deletion — the removed key would merge back in from the
 * previous blob.
 */
export interface CustomThemeSet {
  themes: NamedCustomTheme[]
  activeId: string
}

export const DEFAULT_CUSTOM_THEME_ID = 'default'

/**
 * The theme `Custom` paints: the one the pointer names, else the first, else the default palette.
 *
 * Never empty-handed, because hydration paints the result before the first frame — a hand-edited settings file or
 * a stale pointer must still produce a palette rather than an exception on startup.
 */
export function resolveActiveTheme(set: CustomThemeSet): NamedCustomTheme {
  return (
    set.themes.find((theme) => theme.id === set.activeId) ??
    set.themes[0] ?? {
      id: DEFAULT_CUSTOM_THEME_ID,
      name: '',
      base: DEFAULT_CUSTOM_THEME.base,
      overrides: { ...DEFAULT_CUSTOM_THEME.overrides },
    }
  )
}

/** Append a theme built from `palette` and select it. `id` is the caller's, so tests can be deterministic. */
export function addTheme(
  set: CustomThemeSet,
  palette: CustomTheme,
  name: string,
  id: string,
): CustomThemeSet {
  return {
    themes: [...set.themes, { id, name, base: palette.base, overrides: { ...palette.overrides } }],
    activeId: id,
  }
}

/** Copy a theme into the slot after it and select the copy — beside its source, where the user is looking. */
export function duplicateTheme(
  set: CustomThemeSet,
  sourceId: string,
  name: string,
  id: string,
): CustomThemeSet {
  const index = set.themes.findIndex((theme) => theme.id === sourceId)
  if (index < 0) return set
  const source = set.themes[index]
  const copy: NamedCustomTheme = { id, name, base: source.base, overrides: { ...source.overrides } }
  return {
    themes: [...set.themes.slice(0, index + 1), copy, ...set.themes.slice(index + 1)],
    activeId: id,
  }
}

export function renameTheme(set: CustomThemeSet, id: string, name: string): CustomThemeSet {
  return {
    ...set,
    themes: set.themes.map((theme) => (theme.id === id ? { ...theme, name } : theme)),
  }
}

/** Replace a theme's palette whole. Whole, not merged: an override is removed by its key being absent. */
export function updateTheme(set: CustomThemeSet, id: string, palette: CustomTheme): CustomThemeSet {
  return {
    ...set,
    themes: set.themes.map((theme) =>
      theme.id === id ? { ...theme, base: palette.base, overrides: palette.overrides } : theme,
    ),
  }
}

export function selectTheme(set: CustomThemeSet, id: string): CustomThemeSet {
  return set.themes.some((theme) => theme.id === id) ? { ...set, activeId: id } : set
}

/**
 * Remove a theme. **The last one cannot go**: `Custom` must always have a palette to paint, and an empty list
 * would leave that to a fallback the user can neither see nor edit.
 *
 * Deleting the active theme selects its neighbour — the next one, or the previous when it was last — so the
 * editor lands on something adjacent rather than jumping to the top of the list.
 */
export function deleteTheme(set: CustomThemeSet, id: string): CustomThemeSet {
  const index = set.themes.findIndex((theme) => theme.id === id)
  if (index < 0 || set.themes.length <= 1) return set
  const themes = set.themes.filter((theme) => theme.id !== id)
  if (set.activeId !== id) return { themes, activeId: set.activeId }
  return { themes, activeId: themes[Math.min(index, themes.length - 1)].id }
}
