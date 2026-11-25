import type { ReactNode } from 'react'
import { WorkspaceContext, type WorkspaceTab } from './workspaceContext.js'

export function WorkspaceProvider({
  workspace,
  children,
}: {
  workspace: WorkspaceTab
  children: ReactNode
}) {
  return <WorkspaceContext.Provider value={workspace}>{children}</WorkspaceContext.Provider>
}
