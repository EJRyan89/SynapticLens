import { describe, it, expect } from 'vitest'
import {
  DEFAULT_CUSTOM_THEME_ID,
  addTheme,
  deleteTheme,
  duplicateTheme,
  renameTheme,
  resolveActiveTheme,
  selectTheme,
  updateTheme,
  type CustomThemeSet,
  type NamedCustomTheme,
} from '../shared/customThemes.js'

const theme = (id: string, overrides: Record<string, string> = {}): NamedCustomTheme => ({
  id,
  name: id.toUpperCase(),
  base: 'dark',
  overrides,
})

const set = (activeId: string, ...ids: string[]): CustomThemeSet => ({
  themes: ids.map((id) => theme(id)),
  activeId,
})

describe('resolving the theme Custom paints', () => {
  it('is the one the pointer names', () => {
    expect(resolveActiveTheme(set('b', 'a', 'b')).id).toBe('b')
  })

  it('falls back to the first theme when the pointer names nothing', () => {
    // A hand-edited settings file, or a pointer left behind by a bug, must still paint something rather than
    // leave Custom wearing nothing at all.
    expect(resolveActiveTheme(set('gone', 'a', 'b')).id).toBe('a')
  })

  it('falls back to the default palette when there are no themes at all', () => {
    const resolved = resolveActiveTheme({ themes: [], activeId: 'gone' })

    expect(resolved).toEqual({ id: DEFAULT_CUSTOM_THEME_ID, name: '', base: 'dark', overrides: {} })
  })
})

describe('changing the collection', () => {
  it('adds a theme at the end and makes it the active one', () => {
    const next = addTheme(
      set('a', 'a'),
      { base: 'light', overrides: { err: '#ff0000' } },
      'New',
      'n',
    )

    expect(next.themes.map((t) => t.id)).toEqual(['a', 'n'])
    expect(next.activeId).toBe('n')
    expect(resolveActiveTheme(next)).toEqual({
      id: 'n',
      name: 'New',
      base: 'light',
      overrides: { err: '#ff0000' },
    })
  })

  it('does not share the added overrides object with its source', () => {
    // A theme added from an import or a duplicate must be a copy: editing it may not reach back into the theme
    // it came from, which would make two list entries one palette.
    const source = { base: 'dark' as const, overrides: { err: '#ff0000' } }
    const next = addTheme(set('a', 'a'), source, 'New', 'n')

    expect(resolveActiveTheme(next).overrides).not.toBe(source.overrides)
  })

  it('duplicates a theme beside itself, as a copy, and selects the copy', () => {
    const start: CustomThemeSet = {
      themes: [theme('a', { err: '#ff0000' }), theme('b')],
      activeId: 'b',
    }

    const next = duplicateTheme(start, 'a', 'A (copy)', 'c')

    expect(next.themes.map((t) => t.id)).toEqual(['a', 'c', 'b'])
    expect(next.activeId).toBe('c')
    expect(next.themes[1]).toEqual({
      id: 'c',
      name: 'A (copy)',
      base: 'dark',
      overrides: { err: '#ff0000' },
    })
    expect(next.themes[1].overrides).not.toBe(next.themes[0].overrides)
  })

  it('leaves the set alone when asked to duplicate a theme it does not have', () => {
    const start = set('a', 'a')

    expect(duplicateTheme(start, 'gone', 'x', 'c')).toBe(start)
  })

  it('renames only the named theme', () => {
    const next = renameTheme(set('a', 'a', 'b'), 'b', 'Night shift')

    expect(next.themes.map((t) => t.name)).toEqual(['A', 'Night shift'])
  })

  it('updates the palette of only the named theme, keeping its identity', () => {
    const next = updateTheme(set('a', 'a', 'b'), 'a', {
      base: 'light',
      overrides: { bg: '#ffffff' },
    })

    expect(next.themes[0]).toEqual({
      id: 'a',
      name: 'A',
      base: 'light',
      overrides: { bg: '#ffffff' },
    })
    expect(next.themes[1]).toEqual(theme('b'))
  })

  it('selects a theme it has, and ignores one it does not', () => {
    const start = set('a', 'a', 'b')

    expect(selectTheme(start, 'b').activeId).toBe('b')
    expect(selectTheme(start, 'gone')).toBe(start)
  })
})

describe('deleting a theme', () => {
  it('refuses to delete the last one, because Custom must always have something to paint', () => {
    const start = set('a', 'a')

    expect(deleteTheme(start, 'a')).toBe(start)
  })

  it('keeps the pointer when the deleted theme was not the active one', () => {
    const next = deleteTheme(set('c', 'a', 'b', 'c'), 'a')

    expect(next.themes.map((t) => t.id)).toEqual(['b', 'c'])
    expect(next.activeId).toBe('c')
  })

  it('moves the pointer to the next theme when the active one goes', () => {
    expect(deleteTheme(set('b', 'a', 'b', 'c'), 'b').activeId).toBe('c')
  })

  it('moves the pointer to the previous theme when the active one was last', () => {
    expect(deleteTheme(set('c', 'a', 'b', 'c'), 'c').activeId).toBe('b')
  })

  it('leaves the set alone when asked to delete a theme it does not have', () => {
    const start = set('a', 'a', 'b')

    expect(deleteTheme(start, 'gone')).toBe(start)
  })
})
