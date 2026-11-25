import type { ReactNode } from 'react'

interface PanelProps {
  className?: string
  children?: ReactNode
}

/** Bordered, rounded container. Pass padding via className (e.g. "p-3"). */
export function Panel({ className = '', children }: PanelProps) {
  return <div className={`border border-edge rounded ${className}`}>{children}</div>
}
