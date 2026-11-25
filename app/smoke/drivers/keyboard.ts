import { expect, type Locator, type Page } from '@playwright/test'

/**
 * Whether the focused element is visibly marked: an outline that is drawn, or a ring painted with box-shadow.
 *
 * Read from computed style, which only a real engine has. The app sets no focus styles of its own and removes
 * none, so this is Chromium's default ring everywhere — and what this guards is the day someone adds
 * `outline-none` for looks and takes the only sign of where the keyboard is with it.
 */
export async function expectVisibleFocus(page: Page, where: string): Promise<void> {
  const style = await page.evaluate(() => {
    const el = document.activeElement
    if (!el || el === document.body) return null
    const cs = getComputedStyle(el)
    return {
      element: `${el.tagName.toLowerCase()} "${(el.getAttribute('aria-label') ?? el.textContent ?? '').trim().slice(0, 40)}"`,
      outline: cs.outlineStyle !== 'none' && parseFloat(cs.outlineWidth) > 0,
      ring: cs.boxShadow !== 'none',
    }
  })
  expect.soft(style, `${where}: nothing has focus`).not.toBeNull()
  if (style) {
    expect
      .soft(
        style.outline || style.ring,
        `${where}: ${style.element} has focus and shows no sign of it`,
      )
      .toBe(true)
  }
}

/**
 * Press Tab until `target` has focus, checking every stop on the way shows visible focus. Fails if the target is
 * not reached within `maxStops` — which is the assertion that it can be reached by keyboard at all.
 */
export async function tabTo(page: Page, target: Locator, maxStops = 60): Promise<void> {
  for (let stop = 0; stop < maxStops; stop++) {
    if (await target.evaluate((el) => el === document.activeElement).catch(() => false)) {
      return
    }
    await page.keyboard.press('Tab')
    await expectVisibleFocus(page, `Tab stop ${stop + 1}`)
  }
  throw new Error(`Not reachable by Tab within ${maxStops} stops: ${target.toString()}`)
}

/** Whether focus is currently inside `container`. */
export const focusIsWithin = (container: Locator): Promise<boolean> =>
  container.evaluate((el) => el.contains(document.activeElement))
