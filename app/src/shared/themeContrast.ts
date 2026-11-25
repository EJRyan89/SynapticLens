/**
 * What "this palette is legible" means, in one place.
 *
 * Colour is the one part of the theme nothing else can check: jsdom has no rendering and no layout, so a
 * component test can assert which class an element carries but never whether the result is legible, and the
 * smoke suite looks at a screenshot no assertion reads. Arithmetic over the declarations is the honest check
 * available below a human eye.
 *
 * **This module holds the policy so that two callers cannot disagree about it.** The build-time gate
 * (`__tests__/themeContrast.test.ts`) reads the two built-in palettes out of `index.css` and holds them to it;
 * the settings UI reads a palette the user is editing and reports against it. A palette authored at runtime is
 * invisible to a check that lives inside a test file, which is the same reason an alpha blend was invisible to
 * one that reads `--name: #hex` declarations. Neither caller owns the rules; both ask this module.
 *
 * Deliberately pure: no DOM, no React, no filesystem. It is handed a map of token name to `#rrggbb` and knows
 * nothing about where that came from.
 */

/** WCAG AA for body text. The app's smallest text is the feed and the raw view, so AA is the floor, not AAA. */
export const AA = 4.5

/**
 * The backgrounds the app paints behind text: the page, a panel, the raised surface a row takes on hover, and
 * the selected feed row.
 *
 * **`--surface-selected` clears AA by about 0.3, and no value clears it by much more.** Holding all six
 * foregrounds a feed row carries to 4.5:1 caps how far *any* legal colour can sit from `--bg` and `--surface-2`
 * in luminance — 1.10:1 in light, 1.27:1 in dark — so a selected row is told apart from a hovered one by hue and
 * by its `border-accent` bar, never by that ratio. The thin margin is what the ceiling costs rather than slack in
 * the choice: `--text-muted` binds it in light and `--err` in dark, and a change to either is what this is here
 * to catch.
 */
export const BACKGROUNDS = ['bg', 'surface', 'surface-2', 'surface-selected'] as const

/** Tokens that are not text. Borders answer to WCAG's 3:1 non-text rule, which is deliberately not checked here. */
const NOT_TEXT: ReadonlySet<string> = new Set(['border'])

/**
 * Tokens that are neither text nor one of {@link BACKGROUNDS}, and so are measured only where something else
 * names them. `accent-hover` is the hovered state of an accent-filled control: it is a surface, but only ever
 * behind `accent-fg`, which reaches it through {@link RENDERED_ON}.
 */
const NOT_MEASURED_ALONE: ReadonlySet<string> = new Set(['accent-hover'])

/**
 * Foregrounds that never sit on {@link BACKGROUNDS}, with the backgrounds they do sit on. Everything else is
 * held to all four.
 *
 * Narrower than "check everything against everything" on purpose: a token measured against a surface it cannot
 * reach forces a colour change for a pairing that cannot occur, which is how a gate starts costing more than it
 * catches. Each entry names the component that establishes it, so moving that component means updating this.
 *
 * **This is also why a custom palette is reported rather than blocked.** The map is deliberately conservative,
 * so it can name a pairing that does not actually occur in a layout somebody has themed — which is a bad reason
 * to refuse to save their work.
 */
export const RENDERED_ON: Readonly<Record<string, readonly string[]>> = {
  // `accent-fg` is the label on an accent-filled control — Button's primary variant, in both its states.
  'accent-fg': ['accent', 'accent-hover'],
  // The five syntax roles colour the raw HL7 view, and `syntax-escape` also names escape sequences in the
  // parsed tree — both of which live inside MessageViewer's `bg-surface` panel, and nowhere else. The tree's
  // field rows establish no background of their own, so the second view adds no surface to check against.
  // Two of the roles (`syntax-field`, `syntax-component`) sit between 4.05 and 4.21 against `surface-2`, so
  // widening this without moving them would fail.
  'syntax-segment': ['surface'],
  'syntax-field': ['surface'],
  'syntax-component': ['surface'],
  'syntax-escape': ['surface'],
  'syntax-encoding': ['surface'],
}

/**
 * Every token a theme declares, in the order the editor offers them — grouped as `index.css` groups them, so
 * the panel reads like the stylesheet rather than like an alphabetised dump.
 *
 * A written list, unlike the gate's foreground derivation, because the editor and the importer need the names
 * *before* they have a palette to read them from. `themeContrast.test.ts` holds it to the stylesheet, so
 * declaring a token without adding it here fails the build rather than quietly producing a token nobody can
 * edit.
 */
export const THEME_TOKEN_GROUPS: readonly {
  readonly id: string
  readonly tokens: readonly string[]
}[] = [
  { id: 'surfaces', tokens: ['bg', 'surface', 'surface-2', 'surface-selected', 'border'] },
  { id: 'text', tokens: ['text', 'text-muted'] },
  { id: 'accent', tokens: ['accent', 'accent-hover', 'accent-fg'] },
  { id: 'status', tokens: ['ok', 'warn', 'err'] },
  {
    id: 'syntax',
    tokens: [
      'syntax-segment',
      'syntax-field',
      'syntax-component',
      'syntax-escape',
      'syntax-encoding',
    ],
  },
]

/** Every theme token, flattened. The allow-list an imported file is validated against. */
export const THEME_TOKENS: readonly string[] = THEME_TOKEN_GROUPS.flatMap((g) => g.tokens)

/** `#rrggbb`, lower or upper case. The only form the stylesheet uses and the only form an import accepts. */
export const HEX = /^#[0-9a-fA-F]{6}$/

/** WCAG 2.x relative luminance. */
export function relativeLuminance(hex: string): number {
  const channels = [1, 3, 5].map((at) => parseInt(hex.slice(at, at + 2), 16) / 255)
  const linear = channels.map((c) => (c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4))
  return 0.2126 * linear[0] + 0.7152 * linear[1] + 0.0722 * linear[2]
}

/** WCAG 2.x contrast ratio, 1:1 to 21:1. */
export function contrastRatio(a: string, b: string): number {
  const [hi, lo] = [relativeLuminance(a), relativeLuminance(b)].sort((x, y) => y - x)
  return (hi + 0.05) / (lo + 0.05)
}

/**
 * Every token in a palette that is used as text, **derived from the palette rather than listed** — so a newly
 * declared colour is measured the moment it exists, instead of when somebody remembers to add it to a list.
 */
export function foregroundsOf(tokenNames: Iterable<string>): string[] {
  return [...tokenNames]
    .filter((name) => !(BACKGROUNDS as readonly string[]).includes(name))
    .filter((name) => !NOT_TEXT.has(name))
    .filter((name) => !NOT_MEASURED_ALONE.has(name))
    .sort()
}

/** One foreground/background pairing that falls below {@link AA}. */
interface ContrastFailure {
  readonly token: string
  readonly background: string
  readonly ratio: number
}

/**
 * A pairing that could not be measured because the palette does not define the background.
 *
 * Reported rather than skipped: a check that quietly measures less when its input is worse makes a bad palette
 * look like a good one, which is the failure mode `code-review.md` names as "when analysis stands down, say so".
 */
interface UnresolvedPairing {
  readonly token: string
  readonly background: string
}

export interface ContrastReport {
  readonly failures: readonly ContrastFailure[]
  readonly unresolved: readonly UnresolvedPairing[]
}

/**
 * Measure every foreground in `tokens` against each background it can land on.
 *
 * Failures are returned together rather than one at a time: a palette change moves several at once, and fixing
 * them one build at a time is how the first of these went unnoticed for as long as it did.
 */
export function findContrastFailures(tokens: ReadonlyMap<string, string>): ContrastReport {
  const failures: ContrastFailure[] = []
  const unresolved: UnresolvedPairing[] = []

  for (const token of foregroundsOf(tokens.keys())) {
    for (const background of RENDERED_ON[token] ?? BACKGROUNDS) {
      const behind = tokens.get(background)
      if (behind === undefined) {
        unresolved.push({ token, background })
        continue
      }
      const ratio = contrastRatio(tokens.get(token)!, behind)
      if (ratio < AA) failures.push({ token, background, ratio })
    }
  }

  return { failures, unresolved }
}
