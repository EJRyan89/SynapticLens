import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { describe, it, expect } from 'vitest'
import { AA, RENDERED_ON, THEME_TOKENS, findContrastFailures } from '../shared/themeContrast.js'

// The built-in palettes' gate. The *rules* live in `shared/themeContrast.ts`, because the settings UI holds a
// user's palette to the same ones and two copies of "legible" could drift; this file owns the other half —
// reading the two shipped palettes out of the stylesheet and refusing to ship one that fails.
//
// This started as a syntax-token check and was widened after three status colours were found below AA in the
// light theme, on the raised surface a feed row takes on hover — a pairing nothing had ever measured.
//
// Built with join rather than `new URL(…, import.meta.url)`, for the reason hl7FieldNames.test.ts gives: Vite
// rewrites that form into an asset import.
const css = readFileSync(join(dirname(fileURLToPath(import.meta.url)), '..', 'index.css'), 'utf8')

/** The body of the first CSS block whose selector list contains `selector`. */
function block(selector: string): string {
  const at = css.indexOf(selector)
  expect(at, `no CSS block for ${selector}`).toBeGreaterThanOrEqual(0)
  const open = css.indexOf('{', at)
  return css.slice(open + 1, css.indexOf('}', open))
}

/** Every `--name: #hex` declaration in one block, keyed by name without the leading dashes. */
function hexTokens(body: string): Map<string, string> {
  const found = new Map<string, string>()
  for (const [, name, hex] of body.matchAll(/--([\w-]+):\s*(#[0-9a-fA-F]{6})\s*;/g)) {
    found.set(name, hex)
  }
  return found
}

const themes = {
  light: hexTokens(block("[data-theme='light']")),
  dark: hexTokens(block("[data-theme='dark']")),
}

const THEME_NAMES = ['light', 'dark'] as const

const syntaxNames = (theme: Map<string, string>): string[] =>
  [...theme.keys()].filter((name) => name.startsWith('syntax-')).sort()

describe('theme colour contrast', () => {
  it.each(THEME_NAMES)('keeps every %s foreground legible on the surfaces it lands on', (name) => {
    const { failures, unresolved } = findContrastFailures(themes[name])

    // Reported together rather than one at a time: a palette change moves several at once, and fixing them
    // one build at a time is how the first of these went unnoticed for as long as it did.
    expect(failures, `below ${AA}:1 in ${name}`).toEqual([])
    // A background the palette does not define is measured against nothing, so it must fail loudly rather than
    // shrink the check — a shipped theme declares every surface it names.
    expect(unresolved, `unmeasurable pairings in ${name}`).toEqual([])
  })

  it('holds every foreground to a background that exists', () => {
    // RENDERED_ON is only worth having if it cannot name a token nobody defines — an entry for a renamed
    // foreground would otherwise silently stop checking it.
    for (const token of Object.keys(RENDERED_ON)) {
      expect(themes.light.has(token), `RENDERED_ON names --${token}, which no theme declares`).toBe(
        true,
      )
    }
  })

  it('offers exactly the tokens the stylesheet declares', () => {
    // THEME_TOKENS is a written list because the settings editor and the importer need the names before they
    // have a palette to derive them from — so it is the one part of the module that can drift from the CSS.
    // Declaring a token without adding it there would produce a colour nobody can edit and an import that
    // rejects a valid file, neither of which announces itself.
    expect([...THEME_TOKENS].sort()).toEqual([...themes.light.keys()].sort())
    expect([...THEME_TOKENS].sort()).toEqual([...themes.dark.keys()].sort())
  })

  it('defines the same syntax roles in both themes', () => {
    // A token defined in light only resolves to nothing in dark, and a `text-syntax-x` span then inherits —
    // which looks like plain unhighlighted text rather than like a missing declaration.
    expect(syntaxNames(themes.dark)).toEqual(syntaxNames(themes.light))
    expect(syntaxNames(themes.light).length).toBeGreaterThan(0)
  })

  it('gives each syntax role a colour of its own', () => {
    // Two roles sharing a value is the same as not highlighting one of them, and it is invisible in a diff that
    // adds five plausible-looking hex values.
    for (const name of THEME_NAMES) {
      const values = syntaxNames(themes[name]).map((token) => themes[name].get(token))
      expect(new Set(values).size, `duplicate syntax colours in ${name}`).toBe(values.length)
    }
  })
})
