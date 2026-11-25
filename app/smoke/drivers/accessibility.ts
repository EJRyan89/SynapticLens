import AxeBuilder from '@axe-core/playwright'
import { expect, type Page } from '@playwright/test'

/**
 * The WCAG 2.1 A and AA rules — the level the app is held to. Best-practice rules are left out on purpose: they
 * are advice, and a gate that fails on advice teaches people to disable the gate.
 */
const WCAG_AA = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']

type Violation = Awaited<ReturnType<AxeBuilder['analyze']>>['violations'][number]

/**
 * One line per offending element, so a failure reads as a list of things to fix: the rule, its impact, the
 * element, axe's own one-line summary of what is wrong, and where the rule is explained.
 */
function describe(violations: Violation[]): string {
  return violations
    .flatMap((v) =>
      v.nodes.map(
        (n) =>
          `  ${v.id} (${v.impact ?? 'unrated'}) at ${n.target.join(' ')}\n` +
          `    ${(n.failureSummary ?? v.help).replace(/\s+/g, ' ').trim()}\n` +
          `    ${v.helpUrl}`,
      ),
    )
    .join('\n')
}

/**
 * Wait until nothing on the page is animating. A theme switch runs colour transitions, and axe measuring contrast
 * mid-transition reports the old theme's foreground on the new theme's background — a failure that is not there.
 */
async function settle(page: Page): Promise<void> {
  await page.waitForFunction(() => document.getAnimations().every((a) => a.playState !== 'running'))
}

/**
 * Assert that what is on screen now breaks no WCAG 2.1 A/AA rule axe can check.
 *
 * `screen` names what was being looked at, because one flow scans many screens and "3 violations" says nothing
 * about which. A soft assertion, so one run reports every screen that fails rather than stopping at the first.
 *
 * There is deliberately no way to exclude a rule or an element here. A finding is fixed where it is, and if one
 * ever genuinely has to be lived with, the exception belongs in this file with its selector and its reason — not
 * at a call site, where it would quietly apply to whatever that screen grows into.
 */
export async function expectNoViolations(page: Page, screen: string): Promise<void> {
  await settle(page)
  // Legacy mode runs axe entirely inside the page under test. The default opens a second, blank page to merge
  // results across frames, and Electron cannot create one (Target.createTarget is not supported) — and the app
  // renders no iframes, so the cross-frame merge has nothing to add.
  const { violations } = await new AxeBuilder({ page }).withTags(WCAG_AA).setLegacyMode().analyze()
  expect.soft(violations, `${screen}:\n${describe(violations)}`).toEqual([])
}
