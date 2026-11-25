import { describe, it, expect } from 'vitest'
import { ESLint } from 'eslint'

// Every IPC handler in the main process registers through `guardIpc` (electron/windowSecurity.cjs), which checks the
// sender is the window's own page before the handler runs. One registered on `ipcMain` directly would answer any
// frame while working perfectly — so the direct form is refused, through the real eslint.config.js.
const eslint = new ESLint()

// Sized for the cold path the gate always takes; eslintI18nRule.test.ts gives the full reasoning.
const LINT_TIMEOUT_MS = 120_000

async function refusals(code: string): Promise<string[]> {
  const [result] = await eslint.lintText(code, { filePath: 'electron/__probe__.cjs' })
  return result.messages.filter((m) => m.ruleId === 'no-restricted-syntax').map((m) => m.message)
}

describe('ipcMain lint gate', () => {
  it(
    'refuses a handler registered on ipcMain directly',
    async () => {
      for (const method of ['handle', 'on', 'handleOnce', 'once']) {
        const probe = `const { ipcMain } = require('electron')\nipcMain.${method}('x', () => 1)\n`
        expect(await refusals(probe), method).toEqual([expect.stringContaining('guardIpc')])
      }
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'allows registering through the guard',
    async () => {
      expect(
        await refusals("ipc.handle('x', () => 1)\nipc.on('y', () => {\n  return 2\n})\n"),
      ).toEqual([])
    },
    LINT_TIMEOUT_MS,
  )

  it(
    'keeps the silent-catch selectors in force beside it',
    async () => {
      expect(await refusals('try {\n  f()\n} catch {\n  /* ignore */\n}\n')).toEqual([
        expect.stringContaining('says nothing'),
      ])
    },
    LINT_TIMEOUT_MS,
  )
})
