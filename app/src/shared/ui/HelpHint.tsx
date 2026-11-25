import { useId, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'

interface HelpHintProps {
  /** The subsection's heading. A string, because it also names the control: "About <title>". */
  title: string
  /** The explanation, shown only on request. */
  children: ReactNode
}

/**
 * A subsection heading with its explanation behind an ⓘ control.
 *
 * For a form whose every subsection needs a paragraph the first time and none after — the Generator's message
 * content is five of them, and shown together they put the form's own button below the fold. Hidden by default
 * because the reader who needs it asks once, and every other reader pays for it on every visit otherwise.
 *
 * **Not a tooltip.** A `title` is unreachable by keyboard and silent to a screen reader, and these paragraphs are
 * the only place the form explains itself. The control is a real button with `aria-expanded`, and the paragraph
 * is `hidden` rather than unmounted so `aria-controls` always names an element that exists.
 *
 * Explanation only — what the form does, never what just went wrong. An error or an empty-offer message is
 * state, and belongs beside this, always visible.
 */
export function HelpHint({ title, children }: HelpHintProps) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const id = useId()

  return (
    <div className="space-y-1">
      <div className="flex items-center gap-1">
        <span className="text-xs font-medium">{title}</span>
        <button
          type="button"
          aria-expanded={open}
          aria-controls={id}
          aria-label={t('a11y.aboutTopic', { topic: title })}
          title={t('a11y.aboutTopic', { topic: title })}
          onClick={() => setOpen((o) => !o)}
          className={`rounded px-0.5 text-xs leading-none hover:text-content ${open ? 'text-accent' : 'text-muted'}`}
        >
          ⓘ
        </button>
      </div>
      <p id={id} hidden={!open} className="text-xs text-muted">
        {children}
      </p>
    </div>
  )
}
