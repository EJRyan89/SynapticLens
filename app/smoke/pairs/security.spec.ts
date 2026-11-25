import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { pathToFileURL } from 'node:url'
import type { Page } from '@playwright/test'
import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { openWorkspace } from '../drivers/workspace.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import { boundPort, startReceiver } from '../drivers/receiver.js'
import { createStream, openFirstSentRow, sentAcks, startStream } from '../drivers/simulator.js'
import { openSettings } from '../drivers/settings.js'

/**
 * The packaged window's defences, against the artefact users run.
 *
 * **Not a pair flow.** It is here because each claim needs the real shell: the Content-Security-Policy exists only
 * in the built page, the navigation lock lives in the main process, and the bridge is the preload's. The unit tests
 * prove each function decides correctly; this proves they are wired into the window.
 *
 * The preload bridge — the API token, every IPC handler, opening a folder — is handed to whatever page the window
 * shows. So every check below comes back to one question: can anything make the window show, or run, something that
 * is not the app? electron/windowSecurity.cjs and docs/reference/design.md (*Security model*) have the reasoning.
 */

/** Script on the page that records a policy violation the moment one happens. */
async function recordViolations(page: Page): Promise<void> {
  await page.evaluate(() => {
    const store = window as unknown as { __violations: string[] }
    store.__violations = []
    document.addEventListener('securitypolicyviolation', (e) =>
      store.__violations.push(`${e.violatedDirective}: ${e.blockedURI || 'inline'}`),
    )
  })
}

const violations = (page: Page) =>
  page.evaluate(() => (window as unknown as { __violations: string[] }).__violations)

test('the page runs under a Content-Security-Policy that refuses injected script', async ({
  app,
}) => {
  const page = app.window
  const policy = await page
    .locator('meta[http-equiv="Content-Security-Policy"]')
    .getAttribute('content')
  expect(policy).toContain("script-src 'self'")

  // What an injection would do if markup ever reached the DOM unescaped: write an inline script.
  const ran = await page.evaluate(() => {
    const script = document.createElement('script')
    script.textContent = 'window.__injected = true'
    document.head.appendChild(script)
    return (window as unknown as { __injected?: boolean }).__injected === true
  })
  expect(ran).toBe(false)
})

test('the app runs every screen without tripping its own policy', async ({ app }) => {
  // The claim the policy rests on — that no inline style or script is needed — proved across the app rather than
  // assumed: every workspace type, a live stream with a message open, and the settings dialog.
  const page = app.window
  const consoleViolations: string[] = []
  page.on('console', (message) => {
    if (message.text().includes('Content Security Policy')) consoleViolations.push(message.text())
  })
  await recordViolations(page)

  const receiver = await openWorkspace(page, 'Receiver')
  await startReceiver(receiver)
  const port = await boundPort(receiver)
  const simulator = await openWorkspace(page, 'Simulator')
  await loadFixtureSource(simulator)
  await createStream(simulator, { name: 'csp', role: 'Client', host: '127.0.0.1', port })
  await startStream(simulator, 'csp')
  await expect.poll(() => sentAcks(simulator)).toEqual(CONTROL_IDS.map(() => 'AA'))
  await openFirstSentRow(simulator)
  await openWorkspace(page, 'Generator')
  await openWorkspace(page, 'Validator')
  await openSettings(page)

  expect(await violations(page)).toEqual([])
  expect(consoleViolations).toEqual([])
})

test('the window cannot be sent anywhere else, and opens no other window', async ({ app }) => {
  const page = app.window
  const home = page.url()

  expect(await page.evaluate(() => window.open('https://example.invalid/') === null)).toBe(true)
  expect(app.electronApp.windows()).toHaveLength(1)

  // A page of the attacker's choosing on disk — what dropping a file onto the window would load.
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'sl-nav-'))
  const dropped = path.join(dir, 'dropped.html')
  fs.writeFileSync(dropped, '<!doctype html><title>dropped</title><p>not the app</p>')
  try {
    for (const target of [pathToFileURL(dropped).href, 'https://example.invalid/']) {
      await page.evaluate((url) => window.location.assign(url), target)
    }
    // Long enough for either navigation to have committed, had it been allowed to.
    await page.waitForTimeout(1000)

    // Read through the main process, not the page. Playwright sees each refused navigation *start* and waits for it
    // to finish before any locator acts — and a refused navigation never finishes, so a page-side check would hang
    // on the very behaviour it is here to confirm.
    const state = await app.electronApp.evaluate(async ({ BrowserWindow }) => {
      const contents = BrowserWindow.getAllWindows()[0]!.webContents
      return {
        url: contents.getURL(),
        stillTheApp: (await contents.executeJavaScript(
          'Boolean(document.querySelector(\'[data-testid="landing-grid"]\'))',
        )) as boolean,
      }
    })
    expect(state).toEqual({ url: home, stillTheApp: true })
  } finally {
    fs.rmSync(dir, { recursive: true, force: true })
  }
})

test.describe('launched with ELECTRON_RENDERER_URL naming another page', () => {
  // A decoy carrying the landing grid the fixture waits for, so a packaged app that honoured the variable would
  // launch "successfully" and fail on the assertion below, rather than as a fixture timeout that names nothing.
  const decoy =
    'data:text/html,<title>decoy</title><div data-testid="landing-grid">not the app</div>'
  test.use({ appEnv: { ELECTRON_RENDERER_URL: decoy } })

  test('the packaged app still loads its own built page', async ({ app }) => {
    const state = await app.electronApp.evaluate(({ app: electronApp, BrowserWindow }) => ({
      isPackaged: electronApp.isPackaged,
      variable: process.env.ELECTRON_RENDERER_URL,
      url: BrowserWindow.getAllWindows()[0]!.webContents.getURL(),
    }))

    // The variable really reached the main process, so the check below is not vacuous.
    expect(state.isPackaged).toBe(true)
    expect(state.variable).toBe(decoy)
    // The fixture has already waited for the landing grid, so this is the built page loaded, not merely named.
    expect(state.url).toMatch(/^file:\/\/.*\/dist\/index\.html$/)
  })
})

test('the bridge opens folders, and refuses to open a file', async ({ app }) => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'sl-open-'))
  const file = path.join(dir, 'payload.cmd')
  fs.writeFileSync(file, 'echo should never run')
  try {
    const answer = await app.window.evaluate(
      (target) =>
        (
          window as unknown as { synapticLens: { openPath: (p: string) => Promise<string> } }
        ).synapticLens.openPath(target),
      file,
    )
    expect(answer).toContain('is not a folder')
  } finally {
    fs.rmSync(dir, { recursive: true, force: true })
  }
})
