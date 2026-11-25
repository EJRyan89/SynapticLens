import { useTranslation } from 'react-i18next'
import { Button } from './ui/index.js'

interface StartStopAllBarProps {
  count: number
  onStartAll: () => void
  onStopAll: () => void
}

/**
 * Shared Start All / Stop All control for the Simulator (streams) and Receiver (receivers). Both buttons
 * show whenever there's at least one item; the row is absent when there are none. We deliberately show
 * *both* rather than deriving which single button applies from per-item state — that derivation drifted as
 * individual items were started/stopped, and Start-All/Stop-All are already no-ops for items already in the
 * target state, so there's no harm in always offering both.
 */
export default function StartStopAllBar({ count, onStartAll, onStopAll }: StartStopAllBarProps) {
  const { t } = useTranslation('common')
  if (count === 0) return null

  return (
    <div className="flex gap-2">
      <Button variant="success" className="flex-1" onClick={onStartAll}>
        {t('actions.startAll')}
      </Button>
      <Button variant="danger" className="flex-1" onClick={onStopAll}>
        {t('actions.stopAll')}
      </Button>
    </div>
  )
}
