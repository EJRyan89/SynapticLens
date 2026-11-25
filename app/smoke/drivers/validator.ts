import { label } from '../fixtures/labels.js'
import type { WorkspacePane } from './workspace.js'

/** Drives the Validator workspace through the UI. */

/**
 * Pick a source out of the shared library and check it.
 *
 * The source list is app-global, so the set the Generator produced in *another* workspace is listed here with
 * nothing carrying it between them — which is the pair's medium, and the thing this flow exists to exercise.
 *
 * The row is matched by a name anchored to the start of the accessible name (which reads `<name> (N msgs)`),
 * because a loose match also hits that row's ⤓ save control — a selector that clicks the wrong thing and still
 * passes being worse than one that fails.
 */
export async function validateSource(pane: WorkspacePane, sourceName: string): Promise<void> {
  const escaped = sourceName.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
  await pane.root.getByRole('button', { name: new RegExp(`^${escaped} \\(`) }).click()
  await checkSource(pane)
}

/**
 * Run the check against whatever source is already selected.
 *
 * Split out of the select-and-check pair above for the flow that arrives with a source selected already — a file
 * imported through the shared library panel — so neither has to know how the other got there.
 */
export async function checkSource(pane: WorkspacePane): Promise<void> {
  await pane.root.getByRole('button', { name: label('validator', 'validate') }).click()
}

/**
 * Tick one of the conformance target's profiles, by the catalogue key the settings tree uses.
 *
 * Applying a profile a message does not belong to is the cheapest way to make the Validator produce a finding
 * to act on — a source that validates clean has nothing to click.
 *
 * The profile is a chip whose accessible name is its acronym, so `.short` is the key; the control is still a
 * real `<input type="checkbox">` behind the styling.
 *
 * **Click the label, not the input.** The chip hides its input with `sr-only`, leaving a 1×1 box under the
 * styled label — visible enough that Playwright tries it, covered enough that the hit-target check then fails.
 * `isChecked` keeps the click idempotent, which `check()` gave for free and `click()` does not.
 */
// Only the profile the flows actually apply is declared, so adding a flow that reaches for another one has to
// say so. Namespace-qualified because a smoke driver binds none — it names one per `label()` call.
// i18n-keys: validation:profiles.pcd-dec.short
export async function applyProfile(pane: WorkspacePane, profileKey: string): Promise<void> {
  const box = pane.root.getByRole('checkbox', {
    name: label('validation', `profiles.${profileKey}.short`),
  })
  if (await box.isChecked()) return
  await box.locator('..').click()
}

/**
 * Click a finding's field path, which is the control that leads to the segment the finding is about.
 *
 * `path` is the rendered path as an operator sees it — `MSH.9`, or `OBX[3].3` for a later occurrence.
 *
 * The control's accessible name is that path, **not** its `title`: text content wins the accessible-name
 * computation, so the descriptive title is a supplement for a pointer user rather than the name. Matched
 * `exact`, since `MSH.9` is otherwise a substring of nothing here today but would be of `MSH.90` tomorrow.
 *
 * `.first()` because the seeded fixture is two messages that share every defect, so each path appears twice and
 * an unqualified match trips strict mode. Which of the two is opened does not matter — the flow is about the
 * control leading somewhere, and both lead to their own message.
 */
export async function openFindingSegment(pane: WorkspacePane, path: string): Promise<void> {
  await pane.root.getByRole('button', { name: path, exact: true }).first().click()
}

/**
 * The segment header the viewer has revealed, or null when it has revealed none.
 *
 * Read from `aria-current`, which is what marks the segment a finding pointed at — the same attribute a screen
 * reader would announce, rather than a class name that could change with the styling.
 */
export async function revealedSegment(pane: WorkspacePane): Promise<string | null> {
  const marked = pane.root.locator('[aria-current="true"]')
  return (await marked.count()) === 0 ? null : marked.first().innerText()
}
