import { test, expect } from '../fixtures/app.js'
import { label } from '../fixtures/labels.js'
import { openWorkspace } from '../drivers/workspace.js'
import { openSettings, showSettingsScreen } from '../drivers/settings.js'

/**
 * The tab layout comes back after the app is quit and started again.
 *
 * **Not a pair flow.** It is here because the path from a tab opening to a tab restored crosses the renderer, the
 * main process's debounced write, and a process exit — and the renderer suite runs with none of the last two. What
 * it proves is the end-to-end road: that a layout saved just before a quit is on disk when the app starts again.
 *
 * **What it does not prove on its own is the flush.** Main writes the session 250 ms after the last change, and
 * `before-quit` writes a pending one at once. If the quit took longer than that, the timer wrote it first and the
 * flush was never needed. The flush is pinned by `debouncedSave.test.ts`, which controls the clock; this is the
 * check that the pieces are joined.
 */
test('a tab open at quit is back at the next launch', async ({ app }) => {
  const dialog = await openSettings(app.window)
  await showSettingsScreen(dialog, 'general', 'general')
  await dialog.getByRole('checkbox', { name: label('settings', 'restoreTabs') }).check()
  await app.window.keyboard.press('Escape')
  await dialog.waitFor({ state: 'detached' })

  await openWorkspace(app.window, 'Simulator')

  // An ordering barrier, not a wait for the disk: IPC from one renderer is handled in order, so once main answers
  // with the tab, it has also taken the `session:set` that put it there. Main holds it in memory by then; the
  // write itself may still be pending, which is the case the relaunch is for.
  await expect
    .poll(async () => {
      const saved = (await app.window.evaluate(() =>
        // `window.synapticLens` is typed in src/global.d.ts, which is outside this project's tsconfig.
        (
          window as unknown as { synapticLens: { getSession: () => Promise<unknown> } }
        ).synapticLens.getSession(),
      )) as { tabs?: { displayName: string }[] } | null
      return saved?.tabs?.map((t) => t.displayName)
    })
    .toEqual(['Simulator 1'])

  const relaunched = await app.relaunch()

  // By text rather than accessible name, as `workspaceTab` does: the tab also holds its own rename and close controls.
  await expect(
    relaunched.window.locator('[role="tab"]').filter({ hasText: 'Simulator 1' }),
  ).toBeVisible()
})
