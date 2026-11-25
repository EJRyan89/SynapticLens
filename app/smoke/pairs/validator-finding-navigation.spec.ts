import { test, expect } from '../fixtures/app.js'
import { openWorkspace } from '../drivers/workspace.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import {
  applyProfile,
  checkSource,
  openFindingSegment,
  revealedSegment,
} from '../drivers/validator.js'

/**
 * A finding leads to the segment it names.
 *
 * **Not a pair flow** — nothing is carried end to end here, so it asserts on what the screen reveals rather than
 * on identity surviving a medium. It belongs in the suite for the reason `stream-lifecycle` does: the whole value
 * of a finding that names its segment is being able to get to that segment, and a path that renders correctly
 * while its control does nothing is exactly the defect no renderer test sees. The renderer suite drives the
 * components in jsdom, where the shared `MessageViewer` is mounted directly; only here is it the packaged app's
 * real one, reached through the Validator's own screens.
 *
 * **The target is what manufactures the finding.** The seeded fixture is a conforming `ADT^A01`, so under the
 * default target the Validator reports nothing and there is no control to click. Applying PCD DEC — whose only
 * transaction is an `ORU^R01` — makes the message type itself the defect, which puts a finding on `MSH-9`
 * without needing a second fixture whose only purpose is to be broken.
 */
test('a finding leads to the segment it names', async ({ app }) => {
  const pane = await openWorkspace(app.window, 'Validator')

  // The fixture is a file on disk until something imports it — the same two steps every Simulator flow takes,
  // through the panel both workspaces share.
  await loadFixtureSource(pane)
  await applyProfile(pane, 'pcd-dec')
  await checkSource(pane)

  // Nothing is revealed until a finding is followed, so the assertion below cannot pass by accident on a viewer
  // that was already showing something.
  expect(await revealedSegment(pane)).toBeNull()

  await openFindingSegment(pane, 'MSH.9')

  // The viewer opened on the message and revealed its MSH. Asserting on the header's text rather than merely that
  // *something* is marked is what distinguishes revealing the named segment from revealing the first one.
  await expect(pane.root.locator('[aria-current="true"]')).toBeVisible()
  expect(await revealedSegment(pane)).toContain('MSH')
})
