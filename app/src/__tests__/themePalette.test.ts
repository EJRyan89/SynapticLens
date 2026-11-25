import { describe, it, expect, beforeEach } from 'vitest'
import {
  applyTheme,
  mergePalette,
  parseThemeFile,
  toThemeFile,
  THEME_FILE_VERSION,
} from '../shared/themePalette.js'

describe('merging a patch over a base', () => {
  const base = new Map([
    ['bg', '#f3f4f6'],
    ['err', '#b91c1c'],
    ['text', '#14171c'],
  ])

  it('replaces only what the patch names', () => {
    const merged = mergePalette(base, { err: '#ff0000' })

    expect(merged.get('err')).toBe('#ff0000')
    expect(merged.get('bg')).toBe('#f3f4f6')
    expect(merged.get('text')).toBe('#14171c')
  })

  it('ignores a token the app does not have and a value that is not a hex colour', () => {
    // The merged palette feeds the contrast report, so junk reaching it would be measured as if it were a
    // colour. Same allow-list the importer uses.
    const merged = mergePalette(base, { invented: '#ff0000', err: 'red' })

    expect(merged.has('invented')).toBe(false)
    expect(merged.get('err')).toBe('#b91c1c')
  })
})

describe('painting a theme onto the document', () => {
  let root: HTMLElement

  beforeEach(() => {
    root = document.createElement('html')
  })

  it('selects the base block and writes the overrides over it', () => {
    applyTheme(root, 'dark', { err: '#ff8888', bg: '#101010' })

    expect(root.getAttribute('data-theme')).toBe('dark')
    expect(root.style.getPropertyValue('--err')).toBe('#ff8888')
    expect(root.style.getPropertyValue('--bg')).toBe('#101010')
    // Untouched tokens are left to the stylesheet rather than pinned to a copy of it.
    expect(root.style.getPropertyValue('--text')).toBe('')
  })

  it('clears a previous theme rather than leaving half of it behind', () => {
    // The failure this prevents is a built-in theme still wearing somebody's custom colours after they switch
    // back to it — inline properties outlive a data-theme change.
    applyTheme(root, 'dark', { err: '#ff8888', bg: '#101010' })
    applyTheme(root, 'light', null)

    expect(root.getAttribute('data-theme')).toBe('light')
    expect(root.style.getPropertyValue('--err')).toBe('')
    expect(root.style.getPropertyValue('--bg')).toBe('')
  })

  it('drops an override the app has no token for', () => {
    applyTheme(root, 'light', { invented: '#ff0000', err: 'not-a-colour' })

    expect(root.style.getPropertyValue('--invented')).toBe('')
    expect(root.style.getPropertyValue('--err')).toBe('')
  })
})

describe('the theme file', () => {
  it('round-trips through export and import', () => {
    const theme = { base: 'light' as const, overrides: { err: '#ff0000', bg: '#ffffff' } }
    const parsed = parseThemeFile(JSON.stringify(toThemeFile(theme, '')))

    expect(parsed.rejected).toEqual([])
    expect(parsed.theme).toEqual(theme)
    expect(toThemeFile(theme, '').synapticLensTheme).toBe(THEME_FILE_VERSION)
  })

  it('names an unknown token and a malformed colour instead of dropping them', () => {
    const parsed = parseThemeFile(
      JSON.stringify({ base: 'dark', overrides: { err: '#ff0000', nope: '#ff0000', bg: 'red' } }),
    )

    expect(parsed.theme?.overrides).toEqual({ err: '#ff0000' })
    expect(parsed.rejected).toEqual(expect.arrayContaining(['nope', 'bg']))
  })

  it('normalises case so two files that mean the same palette compare equal', () => {
    expect(
      parseThemeFile('{"base":"dark","overrides":{"err":"#FF0000"}}').theme?.overrides,
    ).toEqual({ err: '#ff0000' })
  })

  it('refuses a file that is not JSON, not an object, or has no overrides map', () => {
    expect(parseThemeFile('not json').theme).toBeNull()
    expect(parseThemeFile('[]').theme).toBeNull()
    expect(parseThemeFile('{"base":"dark"}').theme).toBeNull()
    expect(parseThemeFile('{"base":"dark","overrides":[]}').theme).toBeNull()
  })

  it('carries the theme name through export and import', () => {
    const parsed = parseThemeFile(
      JSON.stringify(toThemeFile({ base: 'dark', overrides: {} }, 'Night shift')),
    )

    expect(parsed.name).toBe('Night shift')
    expect(parsed.rejected).toEqual([])
  })

  it('omits an empty name from the file rather than writing one', () => {
    expect(toThemeFile({ base: 'dark', overrides: {} }, '')).not.toHaveProperty('name')
  })

  it('reads a file with no name, which is every file written before names existed', () => {
    const parsed = parseThemeFile('{"synapticLensTheme":1,"base":"dark","overrides":{}}')

    expect(parsed.theme).not.toBeNull()
    expect(parsed.name).toBeNull()
    expect(parsed.rejected).toEqual([])
  })

  it('refuses a name that is not a string or is too long, and says that it did', () => {
    // A name ends up as a list label and a suggested file name, so the importer bounds it like everything else
    // it reads from a file. The palette itself is still imported.
    for (const name of [42, 'x'.repeat(81)]) {
      const parsed = parseThemeFile(JSON.stringify({ base: 'dark', overrides: {}, name }))

      expect(parsed.theme).not.toBeNull()
      expect(parsed.name).toBeNull()
      expect(parsed.rejected).toContain('name')
    }
  })

  it('falls back to a base it understands, and says that it did', () => {
    const parsed = parseThemeFile('{"base":"neon","overrides":{}}')

    expect(parsed.theme?.base).toBe('dark')
    expect(parsed.rejected).toContain('base')
  })
})
