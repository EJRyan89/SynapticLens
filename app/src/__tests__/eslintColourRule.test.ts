import { describe, it, expect } from 'vitest'
import { ESLint } from 'eslint'

// Exercises the colour selectors of `no-restricted-syntax` end-to-end through the real eslint.config.js, so a
// refactor that drops one — or a second config block that silently replaces the rule's options — fails here
// rather than letting an untheme-able or unmeasurable background back in.
const eslint = new ESLint()

// Sized for the cold path the gate always takes; eslintI18nRule.test.ts gives the full reasoning.
const LINT_TIMEOUT_MS = 120_000

async function colourErrors(className: string): Promise<string[]> {
  const code = `export const a = ${className}`
  const [result] = await eslint.lintText(code, { filePath: 'src/__probe__.tsx' })
  return result.messages.filter((m) => m.ruleId === 'no-restricted-syntax').map((m) => m.message)
}

describe('colour class lint gate', () => {
  it(
    'refuses a background with an opacity modifier, in a string or a template',
    async () => {
      // The contrast gate reads `--name: #hex` declarations, so a blend is a background nothing measures.
      for (const probe of [
        "'border-accent bg-accent/10 ring-1'",
        "'has-[:checked]:bg-accent/15 text-content'",
        '`p-2 ${x ? "a" : "b"} bg-surface/50`',
        "'hover:bg-err/20'",
      ]) {
        expect(await colourErrors(probe), probe).toEqual([expect.stringContaining('alpha blend')])
      }
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'allows an opaque token, and the modal scrim',
    async () => {
      // `bg-black/50` is SettingsDialog's backdrop: the text over it sits on the dialog's own opaque surface.
      for (const probe of [
        "'border-accent bg-surface-selected'",
        "'has-[:checked]:bg-surface-selected'",
        "'fixed inset-0 bg-black/50'",
        "'w-1/2 bg-surface'",
      ]) {
        expect(await colourErrors(probe), probe).toEqual([])
      }
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'refuses a raw palette class',
    async () => {
      expect(await colourErrors("'bg-slate-200 text-content'")).toEqual([
        expect.stringContaining('semantic token'),
      ])
      expect(await colourErrors('`text-sky-600 ${y}`')).toEqual([
        expect.stringContaining('semantic token'),
      ])
    },
    LINT_TIMEOUT_MS,
  )
})
