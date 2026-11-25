import { describe, it, expect } from 'vitest'
import { ESLint } from 'eslint'

// tsconfig.json reads JavaScript, so a test can import an Electron `.cjs` module with the types its JSDoc declares.
// That leaves lint as what keeps JavaScript out of the renderer: any such file under src is refused, through the real
// eslint.config.js.
const eslint = new ESLint()

// Sized for the cold path the gate always takes; eslintI18nRule.test.ts gives the full reasoning.
const LINT_TIMEOUT_MS = 120_000

async function refusals(filePath: string): Promise<string[]> {
  // Valid in every module system, so what is refused is the file, not something it parses as.
  const [result] = await eslint.lintText('const answer = 42\n', { filePath })
  return result.messages.filter((m) => m.ruleId === 'no-restricted-syntax').map((m) => m.message)
}

describe('TypeScript-only lint gate', () => {
  it(
    'refuses a JavaScript module in src, whatever its extension',
    async () => {
      for (const extension of ['js', 'jsx', 'mjs', 'cjs']) {
        expect(await refusals(`src/__probe__.${extension}`), extension).toEqual([
          expect.stringContaining('TypeScript only'),
        ])
      }
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'leaves a TypeScript module in src, and JavaScript outside it, alone',
    async () => {
      expect(await refusals('src/__probe__.ts')).toEqual([])
      expect(await refusals('scripts/__probe__.mjs')).toEqual([])
      expect(await refusals('electron/__probe__.cjs')).toEqual([])
    },
    LINT_TIMEOUT_MS,
  )
})
