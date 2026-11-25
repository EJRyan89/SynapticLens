import type { ReactNode } from 'react'
import { Checkbox } from '../shared/ui'

/**
 * A titled group of settings within a tab. `description` explains what the group does and renders directly
 * under the heading — before the controls — so the explanation is read on the way in, rather than trailing
 * after the inputs where it's easily missed.
 */
export function Section({
  title,
  description,
  children,
}: {
  title: ReactNode
  description?: ReactNode
  children: ReactNode
}) {
  return (
    <section className="mb-5 last:mb-0">
      <h3 className="text-xs font-semibold uppercase tracking-wide text-muted mb-1">{title}</h3>
      {description && <p className="text-xs text-muted mb-3">{description}</p>}
      <div className="space-y-4">{children}</div>
    </section>
  )
}

/** A checkbox with an explanatory hint line beneath it — for grouping several opt-ins under one section. */
export function CheckboxWithHint({
  label,
  hint,
  checked,
  onChange,
}: {
  label: ReactNode
  hint: ReactNode
  checked: boolean
  onChange: (checked: boolean) => void
}) {
  return (
    <div>
      <Checkbox label={label} checked={checked} onChange={(e) => onChange(e.target.checked)} />
      <p className="text-xs text-muted mt-1 ml-6">{hint}</p>
    </div>
  )
}
