import type { Locator, Page } from '@playwright/test'
import { label } from '../fixtures/labels.js'

/**
 * One open workspace tab, and the panel it controls.
 *
 * **Scoping to the panel is not optional.** `WorkspaceHost` keeps every open tab mounted and hides the inactive
 * ones with `display: none`, so an unscoped `getByTestId` matches the hidden tabs too and trips Playwright's
 * strict mode — or worse, a driver silently acts on whichever tab happens to be active. The panel id comes from
 * the tab's own `aria-controls`, so the pairing is read out of the DOM rather than reconstructed.
 */
export interface WorkspacePane {
  readonly tabName: string
  /** Everything inside this workspace, and nothing from any other. */
  readonly root: Locator
  /** Bring this tab to the front. Inactive panels are `display: none`, so nothing in them is clickable. */
  activate(): Promise<void>
}

/**
 * Open a new workspace of `type` through the ＋ menu.
 *
 * The menu is used even for the first tab, where the landing page would also do: one code path for every tab is
 * one fewer thing that can behave differently on the first iteration than on the rest.
 */
export async function openWorkspace(
  window: Page,
  type: 'Simulator' | 'Receiver' | 'Generator' | 'Validator',
  ordinal = 1,
): Promise<WorkspacePane> {
  await window.getByTestId('new-tab').click()
  // `exact` matters: role-name matching is substring by default, and the landing page's card for the same type
  // ends with the very same "New <type>" call to action, so a loose match resolves to two elements.
  await window
    .getByRole('button', { name: label('common', 'workspace.new', { type }), exact: true })
    .click()

  // Tabs are named `<type> <counter>` by useWorkspaces.
  return workspaceTab(window, `${type} ${ordinal}`)
}

/**
 * The pane of a tab already open, however it was opened — the ＋ menu above, or an action inside another
 * workspace, such as the Sources panel's "Open a Generator".
 */
export async function workspaceTab(window: Page, tabName: string): Promise<WorkspacePane> {
  // `filter({ hasText })` rather than an accessible-name match because the tab also contains its own rename and
  // close controls.
  const tab = window.locator('[role="tab"]').filter({ hasText: tabName })
  await tab.waitFor()

  const panelId = await tab.getAttribute('aria-controls')
  if (!panelId) {
    throw new Error(`Tab "${tabName}" has no aria-controls, so its panel cannot be scoped to.`)
  }
  // `panel-<guid>` — safe to interpolate into a selector, and asserted rather than assumed.
  if (!/^panel-[0-9a-f-]+$/i.test(panelId)) {
    throw new Error(`Unexpected panel id "${panelId}"; workspaceTabIds.ts changed shape.`)
  }
  const root = window.locator(`#${panelId}`)

  return {
    tabName,
    root,
    activate: async () => {
      await tab.click()
      await root.waitFor({ state: 'visible' })
    },
  }
}
