import type { ReactNode } from 'react'

type Tone = 'error' | 'warning'

// Whole class strings, never assembled: Tailwind finds classes by reading source, so an interpolated one is never
// generated (docs/guidelines/code-review.md).
const TONES: Record<Tone, { bar: string; title: string }> = {
  error: { bar: 'border-err', title: 'text-err' },
  warning: { bar: 'border-warn', title: 'text-warn' },
}

interface AlertProps {
  /** What happened, in a few words. */
  title: ReactNode
  /** What it means, and what to do. */
  children?: ReactNode
  tone?: Tone
  /**
   * How a screen reader hears it. `alert` interrupts, for something that needs acting on; `status` waits its turn,
   * for a state that is expected to pass on its own.
   */
  live?: 'alert' | 'status'
  /** The way out — a restart, a retry. */
  actions?: ReactNode
  /** Present only when the alert can be put away; the button needs `dismissLabel` for its name. */
  onDismiss?: () => void
  dismissLabel?: string
}

/**
 * A failure with no panel of its own to report it: the backend gone, live updates down, a save that did not happen,
 * a workspace that crashed. One shape for all of them, so each says what happened, what it means and what to do in
 * the same place on the same kind of line.
 */
export function Alert({
  title,
  children,
  tone = 'error',
  live = 'alert',
  actions,
  onDismiss,
  dismissLabel,
}: AlertProps) {
  const { bar, title: titleColour } = TONES[tone]
  return (
    <div
      role={live}
      className={`flex items-start gap-3 border-l-4 ${bar} bg-surface px-3 py-2 text-sm`}
    >
      <div className="flex-1 min-w-0">
        <p className={`font-medium ${titleColour}`}>{title}</p>
        {children && <div className="text-content break-words">{children}</div>}
      </div>
      {actions && <div className="flex shrink-0 gap-2">{actions}</div>}
      {onDismiss && (
        <button
          type="button"
          onClick={onDismiss}
          aria-label={dismissLabel}
          className="shrink-0 text-muted hover:text-content"
        >
          ✕
        </button>
      )}
    </div>
  )
}
