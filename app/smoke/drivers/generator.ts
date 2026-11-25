import { label } from '../fixtures/labels.js'
import type { WorkspacePane } from './workspace.js'

/** Drives the Generator workspace through the UI. */

/**
 * The message type the pair generates.
 *
 * Named here rather than passed in because the library name derives from it — the backend lists an unnamed
 * generated set as `generated-<type>`, which is how the Validator finds it.
 */
const GENERATED_TYPE = 'ADT^A01'

/** The library name the backend gives an unnamed generated set. */
export const GENERATED_SOURCE_NAME = `generated-${GENERATED_TYPE}`

/**
 * Fill in the spec and generate a set.
 *
 * The type is *selected* rather than assumed present: the options come from the backend's own list of
 * synthesisable types, so choosing one asserts the list arrived and carries this type. Returns nothing — what
 * was produced is read from the panel afterwards, by the shared message-set driver.
 */
export async function generateSet(pane: WorkspacePane, count: number): Promise<void> {
  await pane.root.getByTestId('msg-type').selectOption(GENERATED_TYPE)
  await pane.root.getByTestId('count').fill(String(count))
  await pane.root.getByRole('button', { name: label('generator', 'generate') }).click()

  // The set has landed once the panel names it — the point at which the source library holds it and the
  // Validator can be pointed at it.
  await pane.root.getByTestId('generated-name').waitFor()
}
