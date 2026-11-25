import type { Dispatch, SetStateAction } from 'react'
import { useTranslation } from 'react-i18next'
import { Button, HelpHint, Input, NumberInput } from '../shared/ui/index.js'
import { emptySegment, type LocalSegmentRow } from './generationSpec.js'

interface LocalSegmentRowsProps {
  rows: readonly LocalSegmentRow[]
  onChange: Dispatch<SetStateAction<LocalSegmentRow[]>>
}

/**
 * Everything else in the form sets a field; this adds a segment to set fields *on*. A local segment is appended
 * after the ones the structure requires, in the order listed, and arrives bare — so it is valued through the
 * field rows rather than through a second mechanism, which is why it sits directly above them. Nothing here
 * judges an id: which ids are local depends on the conformance target (PAM defines its own `ZBE`), the backend
 * refuses the three unusable cases by name, and that sentence is what the error line under Generate shows.
 */
export default function LocalSegmentRows({ rows, onChange }: LocalSegmentRowsProps) {
  const { t } = useTranslation('generator')

  return (
    <div className="space-y-1 border-t border-edge pt-2">
      <HelpHint title={t('localSegments.title')}>{t('localSegments.hint')}</HelpHint>
      {rows.map((row) => (
        <div key={row.id} className="flex items-center gap-1">
          <Input
            className="min-w-0 flex-1"
            aria-label={t('localSegments.id')}
            placeholder={t('localSegments.idPlaceholder')}
            value={row.segmentId}
            onChange={(e) =>
              onChange((current) =>
                current.map((r) => (r.id === row.id ? { ...r, segmentId: e.target.value } : r)),
              )
            }
          />
          {/* How many of it each message carries, repeated where it stands. No `max`: nothing bounds a
              segment the site defines itself. */}
          <NumberInput
            className="w-14"
            min="1"
            step="1"
            aria-label={t('localSegments.count')}
            value={row.count}
            onValueChange={(n) =>
              onChange((current) =>
                current.map((r) => (r.id === row.id ? { ...r, count: Math.trunc(n) } : r)),
              )
            }
          />
          <Button
            variant="secondary"
            size="sm"
            aria-label={t('localSegments.remove')}
            onClick={() => onChange((current) => current.filter((r) => r.id !== row.id))}
          >
            ✕
          </Button>
        </div>
      ))}
      <Button
        variant="secondary"
        size="sm"
        onClick={() => onChange((current) => [...current, emptySegment()])}
      >
        {t('localSegments.add')}
      </Button>
    </div>
  )
}
