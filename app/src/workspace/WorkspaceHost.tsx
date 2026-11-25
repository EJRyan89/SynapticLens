import type { ComponentType } from 'react'
import { ErrorBoundary } from 'react-error-boundary'
import { WorkspaceProvider } from './WorkspaceProvider.jsx'
import { WorkspaceCrash } from './CrashFallback.jsx'
import { reportError } from '../shared/reportError.js'
import { tabDomId, panelDomId } from './workspaceTabIds.js'
import type { WorkspaceTab, WorkspaceProps } from './workspaceContext.js'
import SimulatorWorkspace from '../simulator/SimulatorWorkspace.jsx'
import ReceiverWorkspace from '../receiver/ReceiverWorkspace.jsx'
import GeneratorWorkspace from '../generator/GeneratorWorkspace.jsx'
import ValidatorWorkspace from '../validator/ValidatorWorkspace.jsx'

// Renders the component for a workspace's type, scoped to its id via context. Each open tab is kept
// mounted (hidden when inactive) so its state and live subscriptions persist across tab switches.
// An unknown type (e.g. an `Analyzer` tab persisted by an older build) renders nothing.
const COMPONENTS: Record<string, ComponentType<WorkspaceProps>> = {
  Simulator: SimulatorWorkspace,
  Receiver: ReceiverWorkspace,
  Generator: GeneratorWorkspace,
  Validator: ValidatorWorkspace,
}

export default function WorkspaceHost({
  tabs,
  activeId,
  onClose,
}: {
  tabs: WorkspaceTab[]
  activeId: string | null
  /** Close a tab — offered by a workspace's crash fallback, beside reloading it. */
  onClose: (workspaceId: string) => void
}) {
  return (
    <div className="flex-1 overflow-hidden">
      {tabs.map((ws) => {
        const Component = COMPONENTS[ws.type]
        // Skip unknown types rather than crashing — a restored session may still carry tabs of a type
        // this build no longer ships (e.g. Analyzer).
        if (!Component) return null
        return (
          // The panel half of the tab relationship: the tab points here with aria-controls, and this points
          // back with aria-labelledby, so a screen reader can say which tab this content belongs to. Inactive
          // panels stay mounted (for their state and live subscriptions) but `display: none` already takes
          // them out of the accessibility tree, so no extra hiding is needed.
          <div
            key={ws.workspaceId}
            role="tabpanel"
            id={panelDomId(ws.workspaceId)}
            aria-labelledby={tabDomId(ws.workspaceId)}
            style={{ display: ws.workspaceId === activeId ? 'block' : 'none' }}
            className="h-full"
          >
            {/* One boundary per tab, so a workspace that throws while rendering takes only itself down: without
                one, React unmounts everything above an uncaught render error and the window goes blank with
                every other tab's state. Reloading remounts the workspace; its backend state is untouched. */}
            <ErrorBoundary
              fallbackRender={({ error, resetErrorBoundary }) => (
                <WorkspaceCrash
                  error={error}
                  onReload={resetErrorBoundary}
                  onClose={() => onClose(ws.workspaceId)}
                />
              )}
              onError={(error) => reportError(`the ${ws.type} workspace crashed`, error)}
            >
              <WorkspaceProvider workspace={ws}>
                <Component initialSourceId={ws.initialSourceId} />
              </WorkspaceProvider>
            </ErrorBoundary>
          </div>
        )
      })}
    </div>
  )
}
