import { useTranslation } from 'react-i18next'
import { useSettings } from './settingsContext.js'
import { Button, Field, Input } from '../shared/ui'
import TransportConfigForm from '../shared/TransportConfigForm.jsx'
import { defaultTransport, type TransportOptions } from '../shared/transportDefaults.js'
import { SENT_COLUMNS, DEFAULT_SENT_COLUMN_IDS } from '../simulator/liveStreamColumns.js'
import { Section } from './SettingsSection.jsx'
import { FeedColumnsPanel, FeedBufferPanel } from './FeedPanels.jsx'
import {
  LIBRARY_PATH,
  SIM_CONNECTION,
  SIM_FEED_COLUMNS,
  RECV_FEED_COLUMNS,
  SIM_FEED_BUFFER,
} from './settingsPaths.js'

/** HL7 → Simulator tab: message library, outbound connection defaults, and sent-feed presentation (`hl7.simulator`). */
export function Hl7SimulatorSettings() {
  const { get, set } = useSettings()
  const { t } = useTranslation('settings')
  const libraryPath = get(LIBRARY_PATH, '') as string
  const canPick = typeof window !== 'undefined' && !!window.synapticLens?.pickDirectory

  const browse = async () => {
    const dir = await window.synapticLens?.pickDirectory(libraryPath || undefined)
    if (dir) set(LIBRARY_PATH, dir)
  }

  return (
    <>
      <Section title={t('sections.messageLibrary')} description={t('libraryHint')}>
        <Field label={t('libraryFolder')}>
          <div className="flex gap-2">
            <Input
              value={libraryPath}
              onChange={(e) => set(LIBRARY_PATH, e.target.value)}
              placeholder="…\\SynapticLens\\messages"
              spellCheck={false}
              className="flex-1 font-mono text-xs"
            />
            {canPick && (
              <Button variant="secondary" onClick={() => void browse()}>
                {t('browse')}
              </Button>
            )}
          </div>
        </Field>
      </Section>

      <Section title={t('sections.connectionDefaults')} description={t('simulatorConnectionHint')}>
        <div aria-label={t('sections.connectionDefaults')} data-testid="sim-connection">
          <TransportConfigForm
            value={get(SIM_CONNECTION, defaultTransport) as TransportOptions}
            onChange={(next) => set(SIM_CONNECTION, next)}
          />
        </div>
      </Section>

      <FeedColumnsPanel
        columnsPath={SIM_FEED_COLUMNS}
        registry={SENT_COLUMNS}
        defaults={DEFAULT_SENT_COLUMN_IDS}
        otherPath={RECV_FEED_COLUMNS}
        copyFromOtherLabel={t('feedColumns.copyFrom.receiver')}
      />
      <FeedBufferPanel bufferPath={SIM_FEED_BUFFER} />
    </>
  )
}
