import { describe, it, expect } from 'vitest'
import {
  flattenCatalogue,
  shapeOf,
  readKeyUse,
  findI18nKeyDrift,
} from '../../scripts/lib/i18n-keys.mjs'

// The gate holds the en catalogue and the code to each other in both directions. Fixtures here are synthetic and
// expectations are independent literals: nothing reads the real catalogues, so a test cannot agree with a mistake
// by sharing its source.
//
// The case worth reading first is "an annotation vouches only for its own shape" — that is the defect this
// change exists for, and it is why four live keys and an undeclared call site sat behind a green gate.

const catalogues = {
  common: {
    types: {
      Simulator: { name: 'Simulator', description: 'Replay' },
      Receiver: { name: 'Receiver', description: 'Listen' },
    },
    landing: { actions: { replay: 'Replay', validate: 'Check' } },
    errors_one: '{{count}} error',
    errors_other: '{{count}} errors',
  },
  validation: { severity: { Error: 'Error' }, spare: 'Nothing renders this' },
}

/** Every catalogue key reached, so a test can isolate the one thing it is about. */
const reachesEverything = {
  path: 'src/Everything.tsx',
  text: [
    "const { t } = useTranslation('common')",
    '// i18n-keys: types.Simulator.name types.Simulator.description',
    '// i18n-keys: types.Receiver.name types.Receiver.description',
    '// i18n-keys: landing.actions.replay landing.actions.validate',
    't(`types.${x}.name`)',
    't(`types.${x}.description`)',
    't(`landing.actions.${a}`)',
    "t('errors', { count })",
    "t('validation:severity.Error')",
    "t('validation:spare')",
  ].join('\n'),
}

describe('flattenCatalogue', () => {
  it('flattens nested objects into dotted keys', () => {
    expect([...flattenCatalogue({ a: { b: 'x', c: { d: 'y' } }, e: 'z' })].sort()).toEqual([
      'a.b',
      'a.c.d',
      'e',
    ])
  })
})

describe('shapeOf', () => {
  it('widens each interpolation and anchors both ends', () => {
    const shape = shapeOf('types.${wt.type}.name')

    expect(shape.test('types.Generator.name')).toBe(true)
    expect(shape.test('types.Simulator.description')).toBe(false)
    // Anchored, so a declaration for a longer key cannot vouch for this shape.
    expect(shape.test('other.types.Generator.name')).toBe(false)
  })

  it('treats the dots in a template as literal', () => {
    // Without escaping, `landing.actions.${x}` would match `landingXactions.replay`.
    expect(shapeOf('landing.actions.${x}').test('landingXactionsYreplay')).toBe(false)
  })
})

describe('readKeyUse', () => {
  it('binds unprefixed keys to the file namespace and lets an explicit one override', () => {
    const use = readKeyUse(
      "const { t } = useTranslation('feed')\nt('rows')\nt('common:actions.stop')",
    )

    expect(use.boundNamespace).toBe('feed')
    expect(use.named).toEqual([
      { namespace: 'feed', key: 'rows' },
      { namespace: 'common', key: 'actions.stop' },
    ])
  })

  it('separates a dynamic template from a static one', () => {
    const use = readKeyUse("useTranslation('common')\nt(`plain.key`)\nt(`types.${x}.name`)")

    expect(use.named).toEqual([{ namespace: 'common', key: 'plain.key' }])
    expect(use.dynamic).toEqual([{ namespace: 'common', template: 'types.${x}.name' }])
  })

  it("reads the smoke suite's label(ns, key), which names its namespace per call", () => {
    const use = readKeyUse(
      "await pane.root.getByRole('button', { name: label('validator', 'validate') })",
    )

    expect(use.named).toContainEqual({ namespace: 'validator', key: 'validate' })
  })
})

describe('findI18nKeyDrift — forward', () => {
  it('reports a key the catalogue does not define', () => {
    const { missing } = findI18nKeyDrift({
      catalogues,
      sources: [
        reachesEverything,
        { path: 'src/A.tsx', text: "useTranslation('common')\nt('landing.actions.invent')" },
      ],
    })

    expect(missing).toEqual(['src/A.tsx: missing key "common:landing.actions.invent"'])
  })

  it('reports a namespace that does not exist', () => {
    const { missing } = findI18nKeyDrift({
      catalogues,
      sources: [reachesEverything, { path: 'src/A.tsx', text: "t('nope:thing')" }],
    })

    expect(missing).toEqual(['src/A.tsx: unknown namespace "nope" for key "thing"'])
  })

  it('accepts a plural key named by its base', () => {
    const { missing } = findI18nKeyDrift({
      catalogues,
      sources: [
        reachesEverything,
        { path: 'src/A.tsx', text: "useTranslation('common')\nt('errors', { count })" },
      ],
    })

    expect(missing).toEqual([])
  })

  /**
   * The defect this change exists for. The old rule asked only whether the *file* carried any annotation, so one
   * declaration vouched for every dynamic key in it — including an unrelated one naming a different key family.
   */
  it('does not let an annotation vouch for a dynamic key of a different shape', () => {
    const { undeclared } = findI18nKeyDrift({
      catalogues,
      sources: [
        reachesEverything,
        {
          path: 'src/Landing.tsx',
          text: [
            "const { t } = useTranslation('common')",
            '// i18n-keys: types.Simulator.name types.Receiver.name',
            't(`types.${wt.type}.name`)',
            't(`landing.actions.${action.labelKey}`)',
          ].join('\n'),
        },
      ],
    })

    expect(undeclared).toEqual([
      'src/Landing.tsx: dynamic key `landing.actions.${action.labelKey}` has no "i18n-keys:" annotation matching it — declare its concrete expansions',
    ])
  })

  it('accepts a dynamic key whose shape an annotation matches', () => {
    const { undeclared } = findI18nKeyDrift({
      catalogues,
      sources: [reachesEverything],
    })

    expect(undeclared).toEqual([])
  })
})

describe('findI18nKeyDrift — reverse', () => {
  it('reports a catalogue key nothing reaches', () => {
    const { unreached } = findI18nKeyDrift({
      catalogues,
      sources: [
        {
          path: 'src/A.tsx',
          text: [
            "const { t } = useTranslation('common')",
            '// i18n-keys: types.Simulator.name types.Simulator.description',
            '// i18n-keys: types.Receiver.name types.Receiver.description',
            '// i18n-keys: landing.actions.replay landing.actions.validate',
            't(`types.${x}.name`)',
            't(`types.${x}.description`)',
            't(`landing.actions.${a}`)',
            "t('errors', { count })",
            "t('validation:severity.Error')",
          ].join('\n'),
        },
      ],
    })

    expect(unreached).toEqual([
      'validation:spare is defined but nothing reaches it — use it, declare it in an "i18n-keys:" annotation, or delete it',
    ])
  })

  it('counts a plural form as reached through its base', () => {
    const { unreached } = findI18nKeyDrift({ catalogues, sources: [reachesEverything] })

    // `errors_one` and `errors_other` are never named; `t('errors', { count })` is what reaches both.
    expect(unreached).toEqual([])
  })

  /**
   * Keys reached through an indirection no regex can follow — a ternary inside `t()`, or a key carried as data —
   * are still reached. Without this the gate would need an allow-list of entries each saying "used, but not like
   * that", which is a list nobody can audit.
   */
  it('counts a bare string literal as reaching a key', () => {
    const { unreached } = findI18nKeyDrift({
      catalogues,
      sources: [
        { ...reachesEverything, text: reachesEverything.text.replace("t('validation:spare')", '') },
        { path: 'src/B.tsx', text: "const key = wide ? 'spare' : 'severity.Error'\nt(key)" },
      ],
    })

    expect(unreached).toEqual([])
  })

  it("counts a smoke selector's label(ns, key) as reaching it", () => {
    const { unreached } = findI18nKeyDrift({
      catalogues,
      sources: [
        { ...reachesEverything, text: reachesEverything.text.replace("t('validation:spare')", '') },
        { path: 'smoke/drivers/a.ts', text: "label('validation', 'spare')" },
      ],
    })

    expect(unreached).toEqual([])
  })
})
