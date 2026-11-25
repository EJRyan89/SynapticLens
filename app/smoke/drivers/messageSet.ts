import { label } from '../fixtures/labels.js'
import type { WorkspacePane } from './workspace.js'

/**
 * Drives the checked-message-set panel — the half the Generator and the Validator share.
 *
 * One driver because it is one component (`MessageSetResult`). Writing a reader per tab would be the suite
 * drifting exactly where the product deliberately does not, which is what `CLAUDE.md`'s parity rule forbids for
 * the Simulator and Receiver and applies here for the same reason.
 */

/** How many messages the panel says were checked, or 0 before anything has been. */
export async function checkedCount(pane: WorkspacePane): Promise<number> {
  const line = pane.root.getByText(/^\d+ messages? checked$/)
  if ((await line.count()) === 0) {
    return 0
  }
  const match = /^(\d+)/.exec(await line.innerText())
  return Number(match?.[1] ?? 0)
}

/**
 * The MSH-10 control ids of the messages in the panel, read by opening each one.
 *
 * Through the UI on purpose: this suite's boundary is the screen, and both tabs' claim is that the operator can
 * see the messages behind a verdict. Reading the ids from the API instead would leave a tab that renders nothing
 * looking perfectly healthy.
 *
 * The raw view rather than the parsed tree — the raw text is the message as it went out, so the field split below
 * is the same one `api.ts` does and needs no agreement with the parsed rendering.
 *
 * `split('|')[9]` is MSH-10 on a raw MSH line, unlike `ParsedMessage` (whose parser inserts the separator at
 * index 1). Deliberately not reconciled: a test that reimplements the parser is testing itself.
 */
export async function controlIdsShown(pane: WorkspacePane, count: number): Promise<string[]> {
  const ids: string[] = []
  for (let index = 0; index < count; index++) {
    await pane.root.getByTestId(`open-message-${index}`).click()

    // `radio`, not `button`: the parsed/raw toggle is the shared `SegmentedControl`, which exposes a radiogroup
    // because that is what a mutually-exclusive choice is. The hand-rolled version it replaced used
    // `aria-pressed` on plain buttons.
    const raw = pane.root.getByRole('radio', { name: label('feed', 'view.raw') })
    await raw.waitFor()
    await raw.click()

    const text = await pane.root.locator('pre').innerText()
    ids.push((text.split(/\r?\n/)[0] ?? '').split('|')[9] ?? '')
  }
  return ids
}
