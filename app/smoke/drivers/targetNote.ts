import type { Locator } from '@playwright/test'
import { label } from '../fixtures/labels.js'

/**
 * Drives `AppTargetNote`, the line that names the app's conformance target beside a check that uses it without a
 * picker of its own. Shared by the Sources panel, the Receiver and the Simulator, so it gets its own driver.
 */

type CheckedThing = 'imports' | 'received' | 'acks'

/**
 * The note beside one of the checks, found by the sentence's fixed opening rather than the whole sentence: the
 * target it names is the suite's seeded one, and that is the settings' business, not this selector's.
 */
export function targetNote(scope: Locator, what: CheckedThing): Locator {
  // i18n-keys: validation:appTarget.imports validation:appTarget.received validation:appTarget.acks
  const opening = label('validation', `appTarget.${what}`).split('{{target}}')[0]!
  return scope.locator('p').filter({ hasText: opening })
}

/** Follow the note's Change, which opens Settings at the page that sets the target. */
export async function changeTarget(note: Locator): Promise<void> {
  await note.getByRole('button', { name: label('validation', 'appTarget.change') }).click()
}
