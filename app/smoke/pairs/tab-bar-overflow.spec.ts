import type { Locator, Page } from '@playwright/test'
import { test, expect } from '../fixtures/app.js'
import { openWorkspace } from '../drivers/workspace.js'

/**
 * The tab strip at the window's minimum size, with more tabs than fit.
 *
 * **Not a pair flow** — nothing crosses a medium. It is here because the defect is layout, and the renderer suite
 * runs in jsdom, which has none: every class on the strip can be right and ＋ still end up past the window's edge.
 * Only a real engine at a real size can say where the controls landed.
 *
 * Two stages, because the strip has two answers to crowding. First the tabs shrink, truncating their labels; past
 * the floor the strip scrolls. Seven tabs reach the first — the count the defect was reported at — and thirteen
 * the second. Each stage asserts it was actually reached, so a change in fonts or padding that stops this crowding
 * the strip fails here rather than passing on a strip that was never under pressure.
 */
test('the tab strip keeps its controls on screen however many tabs are open', async ({ app }) => {
  const { electronApp, window: page } = app

  // The floor main.cjs sets. Setting the outer size, as a user dragging the corner would, rather than the page's.
  await electronApp.evaluate(({ BrowserWindow }) => {
    BrowserWindow.getAllWindows()[0].setSize(1024, 640)
  })
  await page.waitForFunction(() => window.innerWidth <= 1024 && window.innerHeight <= 640)

  const order = ['Simulator', 'Receiver', 'Generator', 'Validator'] as const
  const opened: Record<(typeof order)[number], number> = {
    Simulator: 0,
    Receiver: 0,
    Generator: 0,
    Validator: 0,
  }
  const openUpTo = async (count: number) => {
    for (let i = Object.values(opened).reduce((n, c) => n + c, 0); i < count; i++) {
      const type = order[i % order.length]
      opened[type] += 1
      // Itself part of the assertion: every one of these clicks ＋, which is the control the defect hid.
      await openWorkspace(page, type, opened[type])
    }
  }

  const tabs = page.getByRole('tab')
  const tablist = page.getByRole('tablist')

  await openUpTo(7)
  await expect(tabs).toHaveCount(7)
  expect(await anyLabelTruncated(tabs), 'seven tabs no longer crowd the strip; open more').toBe(
    true,
  )
  await expectControlsOnScreen(page)
  await expectLabelsOnOneLine(tabs)

  await openUpTo(13)
  await expect(tabs).toHaveCount(13)
  expect(
    await tablist.evaluate((el) => el.scrollWidth > el.clientWidth),
    'thirteen tabs no longer overflow the strip; open more',
  ).toBe(true)
  await expectControlsOnScreen(page)
  await expectLabelsOnOneLine(tabs)
  // The tab just opened is the active one, and it is at the far end of a scrolled strip. Not ratio 1: a shrunk
  // tab's width is fractional and the strip scrolls in whole pixels, so a tab scrolled fully into view can still
  // lose a fraction of a pixel to the edge. A tab left off the end is nowhere near 0.99.
  await expect(page.getByRole('tab', { selected: true })).toBeInViewport({ ratio: 0.99 })
})

async function expectControlsOnScreen(page: Page) {
  await expect(page.getByTestId('new-tab')).toBeInViewport({ ratio: 1 })
  await expect(page.getByTestId('open-settings')).toBeInViewport({ ratio: 1 })
}

/**
 * Counts the line boxes of each label's text rather than comparing heights, which a taller badge or a padding
 * change would move without any label wrapping.
 */
async function expectLabelsOnOneLine(tabs: Locator) {
  const lineCounts = await tabs.evaluateAll((els) =>
    els.map((tab) => {
      const label = tab.querySelector('[data-testid="tab-label"]')
      if (!label?.firstChild) return -1
      const range = document.createRange()
      range.selectNodeContents(label)
      return new Set(Array.from(range.getClientRects(), (r) => Math.round(r.top))).size
    }),
  )
  expect(
    lineCounts.every((n) => n === 1),
    `line boxes per tab label: ${lineCounts.join(', ')}`,
  ).toBe(true)
}

async function anyLabelTruncated(tabs: Locator) {
  return tabs.evaluateAll((els) =>
    els.some((tab) => {
      const label = tab.querySelector('[data-testid="tab-label"]')
      return label !== null && label.scrollWidth > label.clientWidth
    }),
  )
}
