import { useTranslation } from 'react-i18next'
import {
  DEFAULT_HL7_STANDARD,
  useSettings,
  type Hl7StandardSetting,
} from '../settings/settingsContext.js'
import { HL7_STANDARD } from '../settings/settingsPaths.js'
import { useShellActions } from '../workspace/shellActions.js'
import { useTargetLabel } from './conformanceTarget.js'

/** Which of the app's silent checks the note sits beside. */
type CheckedThing = 'imports' | 'received' | 'acks'

/**
 * Names the app-wide conformance target beside a check that uses it without a picker of its own: importing a
 * source, a receiver validating what arrives, a stream checking the acknowledgements it reads back.
 *
 * Without it the target is visible only in Settings and in the two tabs that carry their own picker, so a newcomer
 * whose generic set comes back with device-profile findings has nothing on screen saying why. Change opens Settings
 * at the page that sets it, when there is a shell to ask.
 */
export default function AppTargetNote({ what }: { what: CheckedThing }) {
  const { t } = useTranslation('validation')
  const { get } = useSettings()
  const targetLabel = useTargetLabel()
  const shell = useShellActions()
  const target = targetLabel(get(HL7_STANDARD, DEFAULT_HL7_STANDARD) as Hl7StandardSetting)

  return (
    <p className="text-xs text-muted">
      {/* i18n-keys: appTarget.imports appTarget.received appTarget.acks */}
      {t(`appTarget.${what}`, { target })}{' '}
      {shell && (
        <button
          type="button"
          className="underline hover:text-content"
          onClick={() => shell.openSettings({ node: 'hl7', tab: 'hl7General' })}
        >
          {t('appTarget.change')}
        </button>
      )}
    </p>
  )
}
