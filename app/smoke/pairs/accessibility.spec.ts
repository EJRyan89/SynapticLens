import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { label } from '../fixtures/labels.js'
import { openWorkspace } from '../drivers/workspace.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import { boundPort, startReceiver } from '../drivers/receiver.js'
import { createStream, openFirstSentRow, sentAcks, startStream } from '../drivers/simulator.js'
import { generateSet } from '../drivers/generator.js'
import { checkSource } from '../drivers/validator.js'
import { checkedCount } from '../drivers/messageSet.js'
import {
  chooseTheme,
  openSettings,
  SETTINGS_SCREENS,
  showSettingsScreen,
} from '../drivers/settings.js'
import { expectNoViolations } from '../drivers/accessibility.js'

/**
 * Every screen of the packaged app, scanned by axe against WCAG 2.1 A/AA in both built-in themes.
 *
 * **Not a pair flow** — nothing crosses a medium. It is here because what it checks needs a real engine: jsdom
 * computes no styles, so it cannot measure contrast, and `jsx-a11y` reads source, so it cannot see the accessible
 * name a component actually ends up with or an interactive element nested in another at runtime. The token
 * palette's contrast is already held by `themeContrast.test.ts`; this is what catches the colours outside it
 * (the success and danger buttons) and every combination the palette check cannot know is drawn.
 *
 * Each screen is scanned **empty and populated**, because the populated state is where the findings were: a feed
 * long enough to scroll, a viewer, a findings table. And each theme is its own test, so a failure says which.
 */
for (const theme of ['light', 'dark'] as const) {
  test(`every screen meets WCAG 2.1 AA in the ${theme} theme`, async ({ app }) => {
    const page = app.window
    await chooseTheme(page, theme)
    await expectNoViolations(page, 'landing page')

    const dialog = await openSettings(page)
    for (const { node, tabs } of SETTINGS_SCREENS) {
      for (const tab of tabs) {
        await showSettingsScreen(dialog, node, tab)
        await expectNoViolations(page, `settings: ${node} › ${tab}`)
      }
    }
    await page.keyboard.press('Escape')

    const receiver = await openWorkspace(page, 'Receiver')
    await expectNoViolations(page, 'Receiver, empty')
    await startReceiver(receiver)
    const port = await boundPort(receiver)

    const simulator = await openWorkspace(page, 'Simulator')
    await expectNoViolations(page, 'Simulator, empty')
    await loadFixtureSource(simulator)
    await createStream(simulator, { name: 'a11y', role: 'Client', host: '127.0.0.1', port })
    await startStream(simulator, 'a11y')
    await expect.poll(() => sentAcks(simulator)).toEqual(CONTROL_IDS.map(() => 'AA'))
    await openFirstSentRow(simulator)
    await expectNoViolations(page, 'Simulator, a stream sent and a message open')

    // White text on the success and danger buttons has to hold AA under the pointer as well as at rest, and
    // their colours are outside the token palette the unit-level contrast check reads.
    for (const key of ['actions.startAll', 'actions.stopAll'] as const) {
      // i18n-keys: common:actions.startAll common:actions.stopAll
      await simulator.root.getByRole('button', { name: label('common', key) }).hover()
      await expectNoViolations(page, `Simulator, ${key} hovered`)
    }

    await receiver.activate()
    await receiver.root
      .getByRole('grid', { name: label('feed', 'gridLabel.received') })
      .locator('tbody tr')
      .first()
      .click()
    await expectNoViolations(page, 'Receiver, a message received and open')

    const generator = await openWorkspace(page, 'Generator')
    await expectNoViolations(page, 'Generator, empty')
    // The collapsed content section, opened, and a help disclosure inside it: the disclosure's paragraph is
    // `hidden` until it is opened, so the closed state proves nothing about it. A help hint is the one disclosure
    // that names what it controls (`aria-controls`), which is how it is told apart from the section's own toggle.
    await generator.root.getByRole('button', { name: label('generator', 'messageContent') }).click()
    await expectNoViolations(page, 'Generator, message content open')
    await generator.root.locator('button[aria-controls][aria-expanded="false"]').first().click()
    await expectNoViolations(page, 'Generator, a help disclosure open')
    await generateSet(generator, 3)
    await expectNoViolations(page, 'Generator, a set generated')

    const validator = await openWorkspace(page, 'Validator')
    await expectNoViolations(page, 'Validator, empty')
    await loadFixtureSource(validator)
    await checkSource(validator)
    await expect.poll(() => checkedCount(validator)).toBeGreaterThan(0)
    await expectNoViolations(page, 'Validator, a set checked')
  })
}
