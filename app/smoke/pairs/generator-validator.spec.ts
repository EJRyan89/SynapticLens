import { test, expect } from '../fixtures/app.js'
import { openWorkspace } from '../drivers/workspace.js'
import { GENERATED_SOURCE_NAME, generateSet } from '../drivers/generator.js'
import { validateSource } from '../drivers/validator.js'
import { checkedCount, controlIdsShown } from '../drivers/messageSet.js'
import { expectIdentitySurvives } from './pair.js'

const COUNT = 3

/**
 * The Generator/Validator pair: the product's second pair, over a message set rather than a socket.
 *
 * `pair.ts` was written with this one in mind — *"a Simulator is given a source and reports its control ids,
 * whereas a Generator invents them"* — so this is a new instance of the harness, not an extension of it. The
 * medium is the app-global source library: the Generator's output is registered on the same path an import takes,
 * so the Validator finds it in another workspace with nothing passing it across.
 */
test('a message set the Generator invents is the one the Validator checks', async ({ app }) => {
  const generatorPane = await openWorkspace(app.window, 'Generator')
  await generateSet(generatorPane, COUNT)

  const validatorPane = await openWorkspace(app.window, 'Validator')

  await expectIdentitySurvives({
    name: 'Generator → source library → Validator',
    produce: async () => {
      await generatorPane.activate()
      const ids = await controlIdsShown(generatorPane, COUNT)
      await validatorPane.activate()
      await validateSource(validatorPane, GENERATED_SOURCE_NAME)
      return ids
    },
    // Empty until the check has run, so the poll is waiting on the verdict rather than on a panel that will
    // never appear. Opening messages to read them is selection only — nothing here changes what is measured.
    observed: async () => {
      const count = await checkedCount(validatorPane)
      return count === 0 ? [] : controlIdsShown(validatorPane, count)
    },
  })

  // The generator exists to emit what the validator requires, and the two read the same structure map to
  // guarantee it. This is that guarantee asserted end-to-end, through both screens: a clean set generated for a
  // target must come back clean when checked against it.
  await expect(validatorPane.root.getByText(new RegExp(`^0 errors?$`))).toBeVisible()
})
