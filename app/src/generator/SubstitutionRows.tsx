import type { Dispatch, SetStateAction } from 'react'
import { useTranslation } from 'react-i18next'
import {
  Button,
  HelpHint,
  Input,
  Panel,
  SegmentedControl,
  Textarea,
  type SegmentedOption,
} from '../shared/ui/index.js'
import { emptyRow, type FieldValueMode, type SubstitutionRow } from './generationSpec.js'

const MODES: readonly SegmentedOption<FieldValueMode>[] = [
  { value: 'Uniform', label: 'Uniform' },
  { value: 'Cycle', label: 'Cycle' },
]

interface SubstitutionRowsProps {
  rows: readonly SubstitutionRow[]
  onChange: Dispatch<SetStateAction<SubstitutionRow[]>>
}

/**
 * The escape hatch from the typed fields: any field, by path. Applied after the message is built, so an edit
 * here can leave the conformance target — deliberately, and the verdict beside the form is what reports it.
 */
export default function SubstitutionRows({ rows, onChange }: SubstitutionRowsProps) {
  const { t } = useTranslation('generator')
  const update = (id: string, patch: Partial<SubstitutionRow>) =>
    onChange((current) => current.map((r) => (r.id === id ? { ...r, ...patch } : r)))

  return (
    <div className="space-y-1 border-t border-edge pt-2">
      <HelpHint title={t('substitutions.title')}>{t('substitutions.hint')}</HelpHint>
      {rows.map((row) => (
        <Panel key={row.id} className="space-y-1 p-1">
          <div className="flex items-center gap-1">
            <Input
              className="min-w-0 flex-1"
              aria-label={t('substitutions.path')}
              placeholder={t('substitutions.pathPlaceholder')}
              value={row.path}
              onChange={(e) => update(row.id, { path: e.target.value })}
            />
            <Button
              variant="secondary"
              size="sm"
              aria-label={t('substitutions.remove')}
              onClick={() => onChange((current) => current.filter((r) => r.id !== row.id))}
            >
              ✕
            </Button>
          </div>
          <SegmentedControl
            label={t('substitutions.mode')}
            variant="joined"
            options={MODES}
            value={row.mode}
            onChange={(mode) => update(row.id, { mode })}
          />
          <Textarea
            className="w-full"
            rows={row.mode === 'Cycle' ? 3 : 1}
            aria-label={t('substitutions.value')}
            placeholder={t(
              row.mode === 'Cycle'
                ? 'substitutions.cyclePlaceholder'
                : 'substitutions.valuePlaceholder',
            )}
            value={row.text}
            onChange={(e) => update(row.id, { text: e.target.value })}
          />
        </Panel>
      ))}
      <Button
        variant="secondary"
        size="sm"
        onClick={() => onChange((current) => [...current, emptyRow()])}
      >
        {t('substitutions.add')}
      </Button>
    </div>
  )
}
