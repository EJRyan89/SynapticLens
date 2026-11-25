import { useTranslation } from 'react-i18next'
import {
  useSettings,
  DEFAULT_HL7_STANDARD,
  type Hl7StandardSetting,
  type FieldPathNotation,
} from './settingsContext.js'
import { SegmentedControl, type SegmentedOption } from '../shared/ui'
import StandardPicker from '../shared/StandardPicker.jsx'
import { Section, CheckboxWithHint } from './SettingsSection.jsx'
import { APPLY_CLAIMED_TARGET, HL7_STANDARD, PATIENT_ID_DISPLAY } from './settingsPaths.js'
import { DEFAULT_PATIENT_ID_DISPLAY, type PatientIdDisplay } from '../shared/maskPatientId.js'

const NOTATIONS: readonly FieldPathNotation[] = ['dot', 'dash']
const PATIENT_ID_DISPLAYS: readonly PatientIdDisplay[] = ['full', 'masked']

/** HL7 → General tab: module-wide preferences (`hl7`) — conformance target and how field paths display. */
export function Hl7GeneralSettings() {
  const { get, set, fieldPathNotation, setFieldPathNotation } = useSettings()
  const { t } = useTranslation('settings')
  const standard = get(HL7_STANDARD, DEFAULT_HL7_STANDARD) as Hl7StandardSetting
  // i18n-keys: notations.dot notations.dash
  // i18n-keys: patientIdDisplays.full patientIdDisplays.masked
  const patientIdDisplay = get(PATIENT_ID_DISPLAY, DEFAULT_PATIENT_ID_DISPLAY) as PatientIdDisplay
  const patientIdOptions: SegmentedOption<PatientIdDisplay>[] = PATIENT_ID_DISPLAYS.map(
    (value) => ({
      value,
      label: t(`patientIdDisplays.${value}`),
      testId: `patient-id-${value}`,
    }),
  )
  const notationOptions: SegmentedOption<FieldPathNotation>[] = NOTATIONS.map((value) => ({
    value,
    label: t(`notations.${value}`),
    testId: `notation-${value}`,
  }))

  return (
    <>
      <Section title={t('sections.standard')} description={t('standardHint')}>
        <StandardPicker value={standard} onChange={(next) => set(HL7_STANDARD, next)} />
        {/* Beside the target because it decides when this target is set aside: a set whose messages name their
            own profile is checked against that instead — offered by default, taken outright when this is on. */}
        <CheckboxWithHint
          label={t('applyClaimedTarget')}
          hint={t('applyClaimedTargetHint')}
          checked={get(APPLY_CLAIMED_TARGET, false) as boolean}
          onChange={(checked) => set(APPLY_CLAIMED_TARGET, checked)}
        />
      </Section>

      <Section title={t('sections.fieldPath')} description={t('fieldPathHint')}>
        <SegmentedControl
          label={t('sections.fieldPath')}
          options={notationOptions}
          value={fieldPathNotation}
          onChange={setFieldPathNotation}
        />
      </Section>

      <Section title={t('sections.patientId')} description={t('patientIdHint')}>
        <SegmentedControl
          label={t('sections.patientId')}
          options={patientIdOptions}
          value={patientIdDisplay}
          onChange={(value) => set(PATIENT_ID_DISPLAY, value)}
        />
      </Section>
    </>
  )
}
