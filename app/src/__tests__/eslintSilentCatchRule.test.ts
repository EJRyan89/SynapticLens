import { describe, it, expect } from 'vitest'
import { ESLint } from 'eslint'

// Exercises the silent-catch selectors of `no-restricted-syntax` end-to-end through the real eslint.config.js.
// An empty catch turns a failed action into a click that seems to do nothing: the failure is caught, and then
// nothing is said. ESLint's own `no-empty` does not catch that shape — it counts a comment as content, so
// `catch { /* ignore */ }` passes it.
const eslint = new ESLint()

// Sized for the cold path the gate always takes; eslintI18nRule.test.ts gives the full reasoning.
const LINT_TIMEOUT_MS = 120_000

async function silentCatches(code: string, filePath: string): Promise<string[]> {
  // Inside a function, because one probe returns — and a top-level `return` is not a program the type-aware rules
  // can walk. Not exported, since `export` does not parse in the CommonJS probe; only this rule's messages count,
  // so the unused function it leaves is no matter.
  const [result] = await eslint.lintText(`function probe() {\n${code}\n}\n`, { filePath })
  return result.messages.filter((m) => m.ruleId === 'no-restricted-syntax').map((m) => m.message)
}

const SILENT = [
  'try { f() } catch { /* ignore */ }',
  'try { f() } catch (e) {}',
  'p.catch(() => {})',
  'p.catch(function () { /* nothing */ })',
]

const HANDLED = [
  'try { f() } catch (e) { report(e) }',
  'try { f() } catch { return null }',
  'p.catch((e) => report(e))',
  'p.catch(() => fallback)',
]

describe('silent catch lint gate', () => {
  it.each([
    ['the renderer', 'src/__probe__.tsx'],
    // Exempt from the palette rules, which share this rule's block, but not from this one.
    ['a palette-exempt renderer file', 'src/shared/ui/Button.tsx'],
    ['the Electron main process', 'electron/__probe__.cjs'],
  ])(
    'refuses a catch that says nothing, in %s',
    async (_where, filePath) => {
      for (const probe of SILENT) {
        expect(await silentCatches(`${probe}\n`, filePath), probe).toEqual([
          expect.stringContaining('says nothing'),
        ])
      }
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'allows a catch that does something with the failure',
    async () => {
      for (const probe of HANDLED) {
        expect(await silentCatches(`${probe}\n`, 'src/__probe__.tsx'), probe).toEqual([])
      }
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'keeps the palette rules in force beside it, rather than one replacing the other',
    async () => {
      // Both live in one `no-restricted-syntax` list, because a second block setting the rule would replace the
      // first's selectors instead of adding to them.
      expect(await silentCatches("return 'bg-slate-200'", 'src/__probe__.tsx')).toEqual([
        expect.stringContaining('semantic token'),
      ])
    },
    LINT_TIMEOUT_MS,
  )
})
