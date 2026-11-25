import { useState, type ReactNode } from 'react'
import { Panel } from './Panel.jsx'

interface CollapsiblePanelProps {
  title: ReactNode
  /** Collapsed state to use until the user toggles it themselves (may be reactive). */
  defaultCollapsed?: boolean
  className?: string
  children: ReactNode
}

/**
 * A titled section whose body collapses behind a clickable header. `defaultCollapsed` drives the state
 * until the user toggles it, after which their choice sticks — so a caller can pass a reactive default
 * (e.g. "collapse once a stream is running") without overriding a user who deliberately expanded it.
 */
export function CollapsiblePanel({
  title,
  defaultCollapsed = false,
  className = '',
  children,
}: CollapsiblePanelProps) {
  const [userCollapsed, setUserCollapsed] = useState<boolean | null>(null)
  const collapsed = userCollapsed ?? defaultCollapsed

  return (
    <Panel className={className}>
      <button
        type="button"
        aria-expanded={!collapsed}
        onClick={() => setUserCollapsed(!collapsed)}
        className="flex w-full items-center justify-between gap-2 px-3 py-2 text-left text-sm font-medium hover:bg-surface2"
      >
        <span>{title}</span>
        <span aria-hidden className="text-muted text-xs">
          {collapsed ? '▸' : '▾'}
        </span>
      </button>
      {!collapsed && <div className="px-3 pb-3 space-y-2">{children}</div>}
    </Panel>
  )
}
