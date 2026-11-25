import { useTranslation } from 'react-i18next'
import TransportConfigForm from './TransportConfigForm.jsx'
import { Button } from './ui/index.js'
import type { TransportOptions } from './transportDefaults.js'

/**
 * The inline "edit this connection" editor shown under a stream or receiver row.
 *
 * Shared because it is not direction-specific — the deciding test in `CLAUDE.md`'s parity rule. The Simulator and
 * Receiver workspaces each carried the same markup, class strings, `data-testid` and save/cancel pair, differing
 * only in which API call the save makes.
 *
 * `onSave` is passed already wrapped in the workspace's `control`, so a rebind that fails reports its reason on
 * the panel's error line rather than being dropped — rebinding fails for exactly the reasons the user opened
 * this editor.
 */
export default function EditConnectionPanel({
  value,
  onChange,
  onSave,
  onCancel,
}: {
  value: TransportOptions
  onChange: (next: TransportOptions) => void
  onSave: () => void
  onCancel: () => void
}) {
  const { t } = useTranslation('common')
  return (
    <div
      className="mt-1 space-y-2 border-t border-edge pt-2"
      aria-label={t('a11y.editConnection')}
      data-testid="edit-connection"
    >
      <TransportConfigForm value={value} onChange={onChange} />
      <div className="flex gap-1">
        <Button size="sm" onClick={onSave}>
          {t('save')}
        </Button>
        <Button variant="secondary" size="sm" onClick={onCancel}>
          {t('cancel')}
        </Button>
      </div>
    </div>
  )
}
