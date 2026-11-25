import type { Page } from '@playwright/test'
import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { label } from '../fixtures/labels.js'
import { openWorkspace } from '../drivers/workspace.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import { boundPort, startReceiver } from '../drivers/receiver.js'
import { createStream, sentAcks, startStream } from '../drivers/simulator.js'
import { expectVisibleFocus, focusIsWithin, tabTo } from '../drivers/keyboard.js'

/**
 * The main flows with the keyboard alone: no click from the first key to the last assertion.
 *
 * **Not a pair flow.** It is here because focus is something only a real engine moves: jsdom fires the events a
 * key press would, but no browser decides where Tab goes next, and none paints a focus ring. Every Tab stop on the
 * way to each target is checked for visible focus, so the whole tab order is held to it, not just the ends.
 */

const typeOption = (page: Page, type: string) =>
  page.getByRole('button', { name: label('common', 'workspace.new', { type }), exact: true })

test('every workspace type opens with the keyboard alone', async ({ app }) => {
  const page = app.window

  // The first from its landing-page card, whose name runs on into a description — hence the pattern.
  await tabTo(
    page,
    page.getByRole('button', {
      name: new RegExp(label('common', 'workspace.new', { type: 'Simulator' })),
    }),
  )
  await page.keyboard.press('Enter')
  await expect(page.getByRole('tab', { name: /Simulator 1/ })).toBeVisible()

  // The rest from the ＋ menu, which has to open, be walked into and be left again by keyboard.
  for (const type of ['Receiver', 'Generator', 'Validator']) {
    await tabTo(page, page.getByTestId('new-tab'))
    await page.keyboard.press('Enter')
    await expect(page.getByTestId('new-tab')).toHaveAttribute('aria-expanded', 'true')
    await tabTo(page, typeOption(page, type))
    await page.keyboard.press('Enter')
    await expect(page.getByRole('tab', { name: new RegExp(`${type} 1`) })).toBeVisible()
  }

  // Escape closes the menu and hands focus back to ＋, rather than leaving it on an item that has gone.
  await tabTo(page, page.getByTestId('new-tab'))
  await page.keyboard.press('Enter')
  await expect(typeOption(page, 'Receiver')).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(typeOption(page, 'Receiver')).toBeHidden()
  await expect(page.getByTestId('new-tab')).toBeFocused()
})

test('the tab strip moves, renames and closes from the keyboard', async ({ app }) => {
  const page = app.window
  await openWorkspace(page, 'Simulator')
  await openWorkspace(page, 'Receiver')

  const receiverTab = page.getByRole('tab', { name: /Receiver 1/ })
  const simulatorTab = page.getByRole('tab', { name: /Simulator 1/ })
  await tabTo(page, receiverTab)

  await page.keyboard.press('ArrowLeft')
  await expect(simulatorTab).toBeFocused()
  await expect(simulatorTab).toHaveAttribute('aria-selected', 'true')

  await page.keyboard.press('F2')
  const rename = page.getByRole('textbox', { name: label('common', 'a11y.rename') })
  await expect(rename).toBeFocused()
  await rename.fill('Outbound')
  await page.keyboard.press('Enter')
  const renamed = page.getByRole('tab', { name: /Outbound/ })
  await expect(renamed).toBeFocused()
  await expectVisibleFocus(page, 'the renamed tab')

  await page.keyboard.press('Delete')
  await expect(renamed).toHaveCount(0)
  await expect(page.getByRole('tab')).toHaveCount(1)
})

test('settings is a dialog that holds focus while open and gives it back on close', async ({
  app,
}) => {
  const page = app.window
  const gear = page.getByTestId('open-settings')
  await tabTo(page, gear)
  await page.keyboard.press('Enter')

  const dialog = page.getByRole('dialog', { name: label('settings', 'title') })
  await expect(dialog).toBeVisible()
  expect(await focusIsWithin(dialog), 'focus starts inside the dialog').toBe(true)

  // Far more stops than the dialog has controls, in both directions: focus has to wrap within it, never reach
  // the page behind the scrim, which aria-modal tells a screen reader is not there.
  for (const key of ['Tab', 'Shift+Tab']) {
    for (let stop = 1; stop <= 40; stop++) {
      await page.keyboard.press(key)
      expect.soft(await focusIsWithin(dialog), `${key} ×${stop} left the dialog`).toBe(true)
    }
  }

  await page.keyboard.press('Escape')
  await expect(dialog).toBeHidden()
  await expect(gear).toBeFocused()
})

test('a sent message opens from the feed by keyboard', async ({ app }) => {
  const page = app.window
  const receiver = await openWorkspace(page, 'Receiver')
  await startReceiver(receiver)
  const port = await boundPort(receiver)
  const simulator = await openWorkspace(page, 'Simulator')
  await loadFixtureSource(simulator)
  await createStream(simulator, { name: 'keys', role: 'Client', host: '127.0.0.1', port })
  await startStream(simulator, 'keys')
  await expect.poll(() => sentAcks(simulator)).toEqual(CONTROL_IDS.map(() => 'AA'))

  const feed = simulator.root.getByRole('grid', { name: label('feed', 'gridLabel.sent') })
  await tabTo(page, feed.locator('tr[tabindex="0"]'))
  await page.keyboard.press('Home')
  await expectVisibleFocus(page, 'the first feed row')
  await page.keyboard.press('Enter')

  await expect(
    simulator.root.getByRole('button', { name: label('feed', 'a11y.closeViewer') }),
  ).toBeVisible()
})
