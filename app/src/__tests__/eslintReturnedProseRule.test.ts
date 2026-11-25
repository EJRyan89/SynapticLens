import { describe, it, expect } from 'vitest'
import { ESLint } from 'eslint'

// Exercises the returned-prose selectors of `no-restricted-syntax` end-to-end through the real eslint.config.js:
// English composed in a `.ts` module, which neither the JSX-text rule nor `i18n:check` can see. It also holds the
// composition, because these selectors share a list with the colour and silent-catch ones, and a block that set
// the rule again for `.ts` files would quietly drop whichever list it left out.
const eslint = new ESLint()

// Sized for the cold path the gate always takes; eslintI18nRule.test.ts gives the full reasoning.
const LINT_TIMEOUT_MS = 120_000

async function restricted(code: string, filePath = 'src/__probe__.ts'): Promise<string[]> {
  const [result] = await eslint.lintText(code, { filePath })
  return result.messages.filter((m) => m.ruleId === 'no-restricted-syntax').map((m) => m.message)
}

const PROSE = expect.stringContaining('returns English prose')

describe('returned-prose lint gate', () => {
  it(
    'refuses prose a module returns, in a string, a template or an arrow-built object',
    async () => {
      for (const probe of [
        "export function a(): string { return 'just now' }",
        'export function a(n: number): string { return `${n} min ago` }',
        'export function a(n: number): string { return `${n} B` }',
        "export function a(on: boolean): string { return on ? 'just now' : 'ages' }",
        'export const a = (n: number) => ({ detail: `${n} min ago` })',
        "export const a = (): string => 'just now'",
      ]) {
        expect(await restricted(probe), probe).toEqual([PROSE])
      }
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'allows keys, ids, and messages handed to a call',
    async () => {
      for (const probe of [
        "export function a(): { key: string } { return { key: 'landing.age.justNow' } }",
        'export const a = (id: string): string => `tab-${id}`',
        "export function a(): Error { return new Error('something went wrong') }",
        "declare function log(m: string): void\nexport function a(): void { return log('saving the session failed') }",
      ]) {
        expect(await restricted(probe), probe).toEqual([])
      }
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'covers .ts modules only: a component returns class lists, and its JSX text has a rule of its own',
    async () => {
      expect(
        await restricted(
          "export function a(): string { return 'flex gap-2' }",
          'src/__probe__.tsx',
        ),
      ).toEqual([])
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'keeps the colour and silent-catch selectors in force beside it',
    async () => {
      expect(await restricted("export const a = 'bg-slate-500'")).toEqual([
        expect.stringContaining('semantic token'),
      ])
      expect(await restricted('export function a(): void { try { a() } catch {} }')).toEqual([
        expect.stringContaining('This catch says nothing'),
      ])
    },
    LINT_TIMEOUT_MS,
  )
})
