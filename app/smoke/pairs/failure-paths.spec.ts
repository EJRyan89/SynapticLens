import path from 'node:path'
import { test, expect } from '../fixtures/app.js'
import { label } from '../fixtures/labels.js'
import { openWorkspace } from '../drivers/workspace.js'
import { openSettings, showSettingsScreen } from '../drivers/settings.js'
import { killBackend } from '../drivers/backend.js'
import { expectNoViolations } from '../drivers/accessibility.js'

/**
 * What the packaged app says when something underneath it fails.
 *
 * **Not a pair flow.** It is here because both failures need the real thing: a backend process that can actually
 * die, and a folder the real API looks for on a real disk. The renderer suite proves each message is composed
 * correctly from a faked failure; this proves the failures arrive as those messages.
 */

test('a backend that dies mid-session is named, with a restart, and actions say why they fail', async ({
  app,
}) => {
  const page = app.window
  // A workspace first, so the live connection is up: when the backend dies it drops too, and the banner must
  // name the cause — not offer a Reconnect that cannot work against a process that is gone.
  await openWorkspace(page, 'Receiver')

  killBackend(app.electronApp)

  const banner = page
    .getByRole('alert')
    .filter({ hasText: label('common', 'status.backend.exited') })
  await expect(banner).toBeVisible()
  await expect(
    banner.getByRole('button', { name: label('common', 'status.backend.restart') }),
  ).toBeVisible()
  await expect(
    page.getByRole('button', { name: label('common', 'status.live.reconnect') }),
  ).toHaveCount(0)

  // An action now fails fast and says why, rather than doing nothing. Restart itself is not pressed: a relaunched
  // app would escape this suite's control and outlive the test. The IPC handler behind it is unit-tested.
  await page.getByTestId('new-tab').click()
  await page
    .getByRole('button', {
      name: label('common', 'workspace.new', { type: 'Generator' }),
      exact: true,
    })
    .click()
  const notice = page
    .getByRole('alert')
    .filter({ hasText: label('common', 'notices.openTabFailed') })
  await expect(notice).toContainText(label('validation', 'failures.backendUnreachable'))

  await expectNoViolations(page, 'the backend gone, with a notice')
})

test('a library folder that does not exist is named, not listed as empty', async ({ app }) => {
  const page = app.window
  const missing = path.join(path.dirname(app.libraryDir), 'no-such-folder')

  const dialog = await openSettings(page)
  await showSettingsScreen(dialog, 'hl7', 'simulator')
  await dialog.getByLabel(label('settings', 'libraryFolder')).fill(missing)
  await page.keyboard.press('Escape')

  // The landing page's recent sets read the same folder, and name the same failure.
  const sentence = label('validation', 'failures.LibraryDirNotFound', { path: missing })
  await expect(page.getByText(sentence)).toBeVisible()

  const simulator = await openWorkspace(page, 'Simulator')
  await simulator.root
    .getByRole('button', { name: label('library', 'library'), exact: true })
    .click()

  await expect(simulator.root.getByText(sentence)).toBeVisible()
  await expect(simulator.root.getByText(label('library', 'noFiles'))).toHaveCount(0)

  await expectNoViolations(page, 'a missing library folder')
})
