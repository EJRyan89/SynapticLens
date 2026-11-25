import { expect } from '@playwright/test'
import { label } from '../fixtures/labels.js'
import { FIXTURE_FILE_NAME } from '../fixtures/messages.js'
import type { WorkspacePane } from './workspace.js'

/**
 * Drives `SourceLibraryPanel`, which is shared rather than owned by one workspace.
 *
 * It lived in the Simulator driver until a Validator flow needed the same steps. That is the suite's one-driver-
 * per-component rule catching up with the app's own sharing: the panel is one component, so it gets one driver,
 * and a flow reaching it through whichever workspace hosts it composes this with that workspace's driver.
 */

/**
 * Import the seeded fixture from the message library and select it as the workspace's source.
 *
 * No file dialog is involved: the app's library folder is inside the isolated config directory, so the fixture
 * the app fixture wrote is already listed here.
 */
export async function loadFixtureSource(pane: WorkspacePane): Promise<void> {
  // Exact: role-name matching is a case-insensitive substring by default, and once the list holds a source its
  // ⤓ control reads "Save <name> to library" — so a workspace opened after another has loaded something would
  // otherwise resolve three buttons here.
  await pane.root.getByRole('button', { name: label('library', 'library'), exact: true }).click()

  const row = pane.root.locator('li').filter({ hasText: FIXTURE_FILE_NAME })
  await row.getByRole('button', { name: label('library', 'load') }).click()

  // Load selects what it imported, and the workspace's own controls refuse without a selection — so wait for it
  // rather than clicking it. Sources are app-wide and every Load imports afresh, so a second workspace loading the
  // fixture lists two rows of the same name, and only the selection says which one is this workspace's. A click
  // on the name could not tell them apart, and before the list caught up it would pick the other workspace's copy.
  //
  // Anchored to the start of the accessible name, which reads "<file> (N msgs)". A loose match on the file name
  // also hits the row's ⤓ control ("Save <file> to library").
  await expect(
    pane.root.getByRole('button', {
      name: new RegExp(`^${FIXTURE_FILE_NAME.replace('.', '\\.')} \\(`),
      pressed: true,
    }),
  ).toBeVisible()
}

/**
 * A source's row in the panel's list, by its name. Anchored to the start of the accessible name, which reads
 * "<name> (N msgs)", for the reason `loadFixtureSource` gives.
 */
export function sourceRow(pane: WorkspacePane, name: string) {
  const escaped = name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
  return pane.root.getByRole('button', { name: new RegExp(`^${escaped} \\(`) })
}

/** What the panel says while no source is loaded: where one comes from, and the way to a Generator. */
export function noSourcesGuidance(pane: WorkspacePane) {
  return pane.root.getByText(label('library', 'noSources'))
}

/** The panel's way to a Generator while it has no sources; the new tab is the caller's to find. */
export async function openGeneratorFromSources(pane: WorkspacePane): Promise<void> {
  await pane.root.getByRole('button', { name: label('library', 'openGenerator') }).click()
}
