import { describe, it, expect } from 'vitest'
import { ESLint } from 'eslint'

// Exercises the i18next/no-literal-string gate (jsx-text-only) end-to-end through the real
// eslint.config.js, so a refactor that drops the plugin block (or weakens the rule) fails here instead
// of silently letting hardcoded UI text back in. (Snippets use a function component: the rule only
// inspects JSX text inside recognized components — which is how every component in this app is written.)
const eslint = new ESLint()

// The first lint here builds a real TypeScript program through the type-checked config, which costs seconds
// before any assertion runs — and V8 coverage instrumentation roughly doubles it, so vitest's 5s default fails
// the test under `npm run test:coverage` while passing under `npm test`. A timeout that depends on whether
// coverage is on measures the machine, not the rule.
//
// This is the one test in the suite that outgrows even the raised default in vite.config.js: it is slower inside
// the full suite than alone, and several times slower again **when that suite runs immediately after
// `npm ci`**. The gate always takes that cold path, so the timeout is sized for it rather than for what an
// isolated run shows — generously, since a genuine hang still fails, just later.
//
// Raising the *suite* default to cover this test would be the wrong trade — it would give every other test two
// minutes to hang in, to accommodate one that legitimately builds a TypeScript program.
const LINT_TIMEOUT_MS = 120_000

async function i18nErrors(code: string): Promise<string[]> {
  const [result] = await eslint.lintText(code, { filePath: 'src/__probe__.tsx' })
  return result.messages
    .filter((m) => m.ruleId === 'i18next/no-literal-string')
    .map((m) => m.message)
}

describe('i18next/no-literal-string lint gate', () => {
  it(
    'flags hardcoded user-facing JSX text',
    async () => {
      expect(
        await i18nErrors('export function A() { return <div>Hello world</div> }'),
      ).toHaveLength(1)
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'allows translated text and letterless glyphs',
    async () => {
      expect(
        await i18nErrors('export function A() { return <div>{t("greeting")}</div> }'),
      ).toHaveLength(0)
      expect(await i18nErrors('export function A() { return <button>×</button> }')).toHaveLength(0)
    },
    LINT_TIMEOUT_MS,
  )
})
