import { describe, it, expect } from 'vitest'
import {
  AA,
  BACKGROUNDS,
  THEME_TOKENS,
  THEME_TOKEN_GROUPS,
  contrastRatio,
  findContrastFailures,
  foregroundsOf,
  relativeLuminance,
} from '../shared/themeContrast.js'

// The rules themselves, exercised directly. `themeContrast.test.ts` holds the two shipped palettes to them;
// this holds the rules to palettes built for the purpose, including ones that must fail — a check whose
// failing case is never exercised is a check nobody has seen work.

/** The shipped light palette, written out so a change to `index.css` cannot quietly rewrite these cases. */
const LIGHT = new Map<string, string>([
  ['bg', '#f3f4f6'],
  ['surface', '#ffffff'],
  ['surface-2', '#e9ebef'],
  ['surface-selected', '#d4e3ff'],
  ['border', '#d4d7dd'],
  ['text', '#14171c'],
  ['text-muted', '#5b626c'],
  ['accent', '#374151'],
  ['accent-hover', '#1f2937'],
  ['accent-fg', '#ffffff'],
  ['ok', '#166534'],
  ['warn', '#92400e'],
  ['err', '#b91c1c'],
  ['syntax-segment', '#0f766e'],
  ['syntax-field', '#b45309'],
  ['syntax-component', '#6b7280'],
  ['syntax-escape', '#7c3aed'],
  ['syntax-encoding', '#be185d'],
])

const withToken = (token: string, hex: string): Map<string, string> =>
  new Map(LIGHT).set(token, hex)

describe('contrast arithmetic', () => {
  it('puts black on white at the 21:1 ceiling and a colour on itself at the 1:1 floor', () => {
    expect(contrastRatio('#000000', '#ffffff')).toBeCloseTo(21, 5)
    expect(contrastRatio('#7c3aed', '#7c3aed')).toBeCloseTo(1, 5)
  })

  it('is symmetric — the order of the pair cannot change the answer', () => {
    expect(contrastRatio('#b91c1c', '#f3f4f6')).toBeCloseTo(contrastRatio('#f3f4f6', '#b91c1c'), 10)
  })

  it('reads luminance at both ends of the sRGB transfer curve', () => {
    // Below 0.03928 the curve is linear and above it is a power function; a palette can land either side, and
    // getting the branch wrong shifts every dark colour's ratio without changing a light one's.
    expect(relativeLuminance('#000000')).toBeCloseTo(0, 10)
    expect(relativeLuminance('#ffffff')).toBeCloseTo(1, 10)
    expect(relativeLuminance('#050505')).toBeCloseTo(0.001517, 5)
  })
})

describe('which tokens get measured', () => {
  it('drops the backgrounds, the border and accent-hover, and keeps the rest', () => {
    const foregrounds = foregroundsOf(LIGHT.keys())

    for (const background of BACKGROUNDS) expect(foregrounds).not.toContain(background)
    // Borders answer to WCAG's 3:1 non-text rule, which is deliberately out of scope.
    expect(foregrounds).not.toContain('border')
    // A surface, but only ever behind accent-fg, which reaches it through RENDERED_ON.
    expect(foregrounds).not.toContain('accent-hover')

    expect(foregrounds).toContain('text-muted')
    expect(foregrounds).toContain('err')
    expect(foregrounds).toContain('syntax-escape')
  })

  it('derives from the palette, so a token nobody listed is still measured', () => {
    // The property the gate depends on: a colour is measured because it exists, not because it was added to a
    // list. Written as its own case because losing it would leave every existing test green.
    expect(foregroundsOf(withToken('invented-role', '#ff0000').keys())).toContain('invented-role')
  })
})

describe('finding failures', () => {
  it('passes the shipped light palette', () => {
    expect(findContrastFailures(LIGHT)).toEqual({ failures: [], unresolved: [] })
  })

  it('reports a planted failure, naming the token, the background and the ratio', () => {
    // --text-muted moved to a value that fails on the two lightest surfaces and passes on the two darkest.
    const planted = withToken('text-muted', '#9aa0a8')
    const { failures } = findContrastFailures(planted)

    expect(failures).toContainEqual({
      token: 'text-muted',
      background: 'surface',
      ratio: contrastRatio('#9aa0a8', '#ffffff'),
    })
    expect(failures).toContainEqual({
      token: 'text-muted',
      background: 'bg',
      ratio: expect.closeTo(2.39, 2) as number,
    })
    // Every reported ratio really is below the bar, and the pairing really is the planted token.
    for (const failure of failures) {
      expect(failure.token).toBe('text-muted')
      expect(failure.ratio).toBeLessThan(AA)
    }
  })

  it('does not measure a syntax role against a surface it never renders on', () => {
    // syntax-field is pinned to --surface by RENDERED_ON. This value fails badly against --surface-2, which
    // the raw view never paints, and passes against --surface, which it does. A check that widened to "every
    // background" would report it, and the fix would be a colour change for a pairing that cannot occur.
    const planted = withToken('syntax-field', '#717171')
    expect(contrastRatio('#717171', '#e9ebef')).toBeLessThan(AA)
    expect(contrastRatio('#717171', '#ffffff')).toBeGreaterThanOrEqual(AA)

    expect(findContrastFailures(planted).failures).toEqual([])
  })

  it('reports a background it cannot resolve instead of quietly measuring less', () => {
    const incomplete = new Map(LIGHT)
    incomplete.delete('surface-2')

    const { unresolved } = findContrastFailures(incomplete)

    expect(unresolved.length).toBeGreaterThan(0)
    for (const pairing of unresolved) expect(pairing.background).toBe('surface-2')
    // The tokens pinned away from surface-2 are not among them.
    expect(unresolved.map((p) => p.token)).not.toContain('syntax-field')
  })
})

describe('the token list the editor and the importer share', () => {
  it('lists every token once', () => {
    expect(new Set(THEME_TOKENS).size).toBe(THEME_TOKENS.length)
  })

  it('groups every token it lists, and lists every token it groups', () => {
    expect([...THEME_TOKENS].sort()).toEqual(THEME_TOKEN_GROUPS.flatMap((g) => g.tokens).sort())
    expect(THEME_TOKEN_GROUPS.every((g) => g.tokens.length > 0)).toBe(true)
  })
})
