import { useTranslation } from 'react-i18next'
import { useSettings } from './settingsContext.js'
import TransportConfigForm from '../shared/TransportConfigForm.jsx'
import { defaultTransport, type TransportOptions } from '../shared/transportDefaults.js'
import { RECEIVED_COLUMNS, DEFAULT_RECEIVED_COLUMN_IDS } from '../receiver/receivedStreamColumns.js'
import { Section } from './SettingsSection.jsx'
import { FeedColumnsPanel, FeedBufferPanel } from './FeedPanels.jsx'
import {
  RECV_CONNECTION,
  RECV_FEED_COLUMNS,
  SIM_FEED_COLUMNS,
  RECV_FEED_BUFFER,
} from './settingsPaths.js'

/** HL7 → Receiver tab: inbound listener connection defaults + received-feed presentation (`hl7.receiver`). */
export function Hl7ReceiverSettings() {
  const { get, set } = useSettings()
  const { t } = useTranslation('settings')

  return (
    <>
      <Section title={t('sections.connectionDefaults')} description={t('receiverConnectionHint')}>
        <div aria-label={t('sections.connectionDefaults')} data-testid="recv-connection">
          <TransportConfigForm
            value={
              get(RECV_CONNECTION, {
                ...defaultTransport,
                role: 'Server',
                host: '',
                port: 8000,
              }) as TransportOptions
            }
            onChange={(next) => set(RECV_CONNECTION, next)}
          />
        </div>
      </Section>

      <FeedColumnsPanel
        columnsPath={RECV_FEED_COLUMNS}
        registry={RECEIVED_COLUMNS}
        defaults={DEFAULT_RECEIVED_COLUMN_IDS}
        otherPath={SIM_FEED_COLUMNS}
        copyFromOtherLabel={t('feedColumns.copyFrom.simulator')}
      />
      <FeedBufferPanel bufferPath={RECV_FEED_BUFFER} />
    </>
  )
}
