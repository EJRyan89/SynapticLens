import type { Locator, Page } from '@playwright/test'
import { label } from '../fixtures/labels.js'

/**
 * The settings dialog, opened from the header gear.
 *
 * Named by its own title, so a second dialog on screen could never be mistaken for it.
 */
export async function openSettings(page: Page): Promise<Locator> {
  await page.getByTestId('open-settings').click()
  const dialog = page.getByRole('dialog', { name: label('settings', 'title') })
  await dialog.waitFor()
  return dialog
}

/**
 * Every node of the settings dialog and the tabs under it, by the ids `SettingsDialog`'s registry gives them
 * (`settings-node-<node>`, `settings-tab-<tab>`). By id rather than by name because names repeat: the General node
 * and the General tab under each node all read "General". A tab only renders while its node is shown, which is why
 * a tab is always shown after its node.
 */
export const SETTINGS_SCREENS = [
  { node: 'general', tabs: ['general', 'theme'] },
  { node: 'hl7', tabs: ['hl7General', 'simulator', 'receiver'] },
] as const

/** Bring a node of an open settings dialog to the front, and optionally one of its tabs. */
export async function showSettingsScreen(
  dialog: Locator,
  node: string,
  tab?: string,
): Promise<void> {
  await dialog.locator(`[id="settings-node-${node}"]`).click()
  if (tab) {
    await dialog.locator(`[id="settings-tab-${tab}"]`).click()
  }
}

/**
 * Switch the app to a built-in theme through the settings dialog, as a user would, and close it.
 *
 * Through the UI rather than by seeding the settings file, so a theme control that stopped working would fail
 * here — and so the fixture, which every flow shares, stays the same for all of them.
 */
export async function chooseTheme(page: Page, theme: 'light' | 'dark'): Promise<void> {
  const dialog = await openSettings(page)
  await showSettingsScreen(dialog, 'general', 'general')
  // i18n-keys: settings:themes.light settings:themes.dark
  await dialog.getByRole('radio', { name: label('settings', `themes.${theme}`) }).click()
  await page.locator(`html[data-theme="${theme}"]`).waitFor({ state: 'attached' })
  await page.keyboard.press('Escape')
  await dialog.waitFor({ state: 'detached' })
}
