import { test, expect } from '../fixtures/app.js'
import { openWorkspace, workspaceTab } from '../drivers/workspace.js'
import { GENERATED_SOURCE_NAME, generateSet } from '../drivers/generator.js'
import { noSourcesGuidance, openGeneratorFromSources, sourceRow } from '../drivers/sourceLibrary.js'
import { listensOnThisMachine, noReceiversYet } from '../drivers/receiver.js'
import { changeTarget, targetNote } from '../drivers/targetNote.js'
import { expectNoViolations } from '../drivers/accessibility.js'
import { label } from '../fixtures/labels.js'

/**
 * What a newcomer meets: no sources, no streams, no receivers — and a conformance target they never chose.
 *
 * The fixture seeds a file into the library *folder*, but the Sources list is the registry, which every launch
 * starts empty, so these screens are the first-run ones without anything to undo.
 */

test('an empty Sources panel leads to a Generator, and what it makes reaches the tab that asked', async ({
  app,
}) => {
  const simulator = await openWorkspace(app.window, 'Simulator')

  await expect(noSourcesGuidance(simulator)).toBeVisible()
  await expect(simulator.root.getByText(label('simulator', 'noneYet'))).toBeVisible()
  await expect(targetNote(simulator.root, 'imports')).toBeVisible()
  await expect(targetNote(simulator.root, 'acks')).toBeVisible()
  await expectNoViolations(app.window, 'Simulator, before the first source')

  await openGeneratorFromSources(simulator)
  const generator = await workspaceTab(app.window, 'Generator 1')
  await generateSet(generator, 2)

  // The Simulator was open throughout and is not reopened: the library announces the new set to every tab.
  await simulator.activate()
  await expect(sourceRow(simulator, GENERATED_SOURCE_NAME)).toBeVisible()
  await expect(noSourcesGuidance(simulator)).toHaveCount(0)
})

// The issue's own case: a Validator open before the set exists lists it once a Generator makes it.
test('a Validator opened first lists a set generated after it', async ({ app }) => {
  const validator = await openWorkspace(app.window, 'Validator')
  await expect(noSourcesGuidance(validator)).toBeVisible()

  const generator = await openWorkspace(app.window, 'Generator')
  await generateSet(generator, 2)

  await validator.activate()
  await expect(sourceRow(validator, GENERATED_SOURCE_NAME)).toBeVisible()
})

test('a Receiver says where it will listen, and its target note opens the page that sets the target', async ({
  app,
}) => {
  const receiver = await openWorkspace(app.window, 'Receiver')

  await expect(noReceiversYet(receiver)).toContainText(await listensOnThisMachine(receiver))
  await receiver.root.getByTestId('port').fill('9123')
  await expect(noReceiversYet(receiver)).toContainText(await listensOnThisMachine(receiver))
  await expectNoViolations(app.window, 'Receiver, before the first receiver')

  await changeTarget(targetNote(receiver.root, 'received'))

  const dialog = app.window.getByRole('dialog', { name: label('settings', 'title') })
  await expect(dialog.locator('[id="settings-node-hl7"]')).toHaveAttribute('aria-selected', 'true')
  await expect(dialog.locator('[id="settings-tab-hl7General"]')).toHaveAttribute(
    'aria-selected',
    'true',
  )
})
