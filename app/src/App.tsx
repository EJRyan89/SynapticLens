import { useMemo, useState } from 'react'
import './index.css'
import TabBar from './workspace/TabBar.jsx'
import WorkspaceHost from './workspace/WorkspaceHost.jsx'
import Landing from './workspace/Landing.jsx'
import SettingsDialog from './settings/SettingsDialog.jsx'
import { useWorkspaces } from './workspace/useWorkspaces.js'
import { hl7LibrarySection } from './workspace/recentSources.js'
import StatusBanner from './workspace/StatusBanner.jsx'
import Notices from './workspace/Notices.jsx'
import { useShellAction } from './workspace/useShellAction.js'
import {
  ShellActionsContext,
  type SettingsLocation,
  type ShellActions,
} from './workspace/shellActions.js'
import {
  useSettings,
  DEFAULT_HL7_STANDARD,
  type Hl7StandardSetting,
  type LandingLayout,
} from './settings/settingsContext.js'
import { LANDING_LAYOUT, LIBRARY_PATH } from './settings/settingsPaths.js'

export default function App() {
  const { tabs, activeId, setActiveId, open, rename, close } = useWorkspaces()
  const [settingsOpen, setSettingsOpen] = useState(false)
  const [settingsAt, setSettingsAt] = useState<SettingsLocation | null>(null)
  const { get } = useSettings()

  const libraryPath = get(LIBRARY_PATH, '') as string
  const standard = get('hl7.standard', DEFAULT_HL7_STANDARD) as Hl7StandardSetting
  const landingLayout = get(LANDING_LAYOUT, 'cardsAndRecent') as LandingLayout

  /**
   * The composition point: the shell knows *that* there are landing providers, this is where it learns which.
   * Adding a protocol adds a line here and a module beside `recentSources`; `Landing` itself stays generic.
   *
   * Memoised on what the providers close over, because `Landing` resolves them in an effect keyed on the array
   * — a fresh array every render would re-list the library on every render.
   */
  const landingProviders = useMemo(
    () => [hl7LibrarySection(libraryPath, standard)],
    [libraryPath, standard],
  )

  // Tab operations call the API and can fail, and the shell has no error line of its own — so a failure is a
  // notice, under the banner, rather than a click that silently did nothing.
  const tabAction = useShellAction()

  // What a panel inside a workspace may ask of the shell. Memoised, because every consumer of the context re-renders
  // when its value changes identity, and both callbacks it closes over are already stable.
  const shellActions: ShellActions = useMemo(
    () => ({
      openWorkspace: (type) => tabAction('openTabFailed', open(type)),
      openSettings: (at) => {
        setSettingsAt(at ?? null)
        setSettingsOpen(true)
      },
    }),
    [tabAction, open],
  )

  return (
    <ShellActionsContext.Provider value={shellActions}>
      <div className="flex flex-col h-screen bg-bg text-content">
        <TabBar
          tabs={tabs}
          activeId={activeId}
          onSelect={setActiveId}
          onRename={(id, displayName) => tabAction('renameTabFailed', rename(id, displayName))}
          onClose={(id) => tabAction('closeTabFailed', close(id))}
          onOpen={(type) => tabAction('openTabFailed', open(type))}
          onOpenSettings={() => shellActions.openSettings()}
        />
        {/* Everything every workspace depends on, then whatever the shell itself failed to do. Above the workspaces
            rather than inside one, because neither belongs to a tab. */}
        <StatusBanner />
        <Notices />

        {tabs.length === 0 ? (
          <Landing
            onOpen={(type, sourceId) => tabAction('openTabFailed', open(type, sourceId))}
            providers={landingProviders}
            layout={landingLayout}
          />
        ) : (
          <WorkspaceHost
            tabs={tabs}
            activeId={activeId}
            onClose={(id) => tabAction('closeTabFailed', close(id))}
          />
        )}

        <SettingsDialog
          open={settingsOpen}
          at={settingsAt}
          onClose={() => setSettingsOpen(false)}
        />
      </div>
    </ShellActionsContext.Provider>
  )
}
