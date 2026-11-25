import { useTranslation } from 'react-i18next'
import { Field, HelpHint, Input, Select } from '../shared/ui/index.js'
import {
  CONTENT_FIELDS,
  DEMOGRAPHIC_FIELDS,
  type AdministrativeSex,
  type ContentField,
} from './generationSpec.js'

const SEXES: readonly AdministrativeSex[] = [
  'Female',
  'Male',
  'Other',
  'Unknown',
  'Ambiguous',
  'NotApplicable',
]

interface ContentFieldsSectionProps {
  content: Partial<Record<ContentField, string>>
  onContentChange: (field: ContentField, value: string) => void
  birthDate: string
  onBirthDateChange: (value: string) => void
  sex: AdministrativeSex | ''
  onSexChange: (value: AdministrativeSex | '') => void
}

/** The MSH and PID values a generated set carries, then the patient's demographics. */
export default function ContentFieldsSection({
  content,
  onContentChange,
  birthDate,
  onBirthDateChange,
  sex,
  onSexChange,
}: ContentFieldsSectionProps) {
  const { t } = useTranslation('generator')

  return (
    <>
      {/* i18n-keys: fields.sendingApplication fields.sendingFacility fields.receivingApplication
          i18n-keys: fields.receivingFacility fields.patientId fields.patientFamilyName
          i18n-keys: fields.patientGivenName */}
      {CONTENT_FIELDS.map((field) => (
        <Field key={field} label={t(`fields.${field}`)}>
          <Input
            placeholder={t('defaultPlaceholder')}
            value={content[field] ?? ''}
            onChange={(e) => onContentChange(field, e.target.value)}
          />
        </Field>
      ))}

      {/* Demographics, whose default is *unvalued* rather than a working value — so they get their own
          heading and a placeholder that says so, rather than sitting among fields where blank means
          "keep the default".
          i18n-keys: fields.patientStreet fields.patientCity fields.patientState
          i18n-keys: fields.patientPostalCode fields.patientPhone */}
      <div className="space-y-1 border-t border-edge pt-2">
        <HelpHint title={t('demographics.title')}>{t('demographics.hint')}</HelpHint>
        {/* A date input rather than a text box: PID-7 is a DTM whose format the profiles constrain, and
            the picker's YYYY-MM-DD is what the backend's DateOnly reads. A malformed birth date is
            therefore not something this form can produce. */}
        <Field label={t('fields.patientBirthDate')}>
          <Input
            type="date"
            value={birthDate}
            onChange={(e) => onBirthDateChange(e.target.value)}
          />
        </Field>
        {/* And a Select rather than a text box for the same reason one step further: PID-8 is table-coded,
            so the members come from the contract and the codes never appear in the renderer at all.
            i18n-keys: sex.Female sex.Male sex.Other sex.Unknown sex.Ambiguous sex.NotApplicable */}
        <Field label={t('fields.patientSex')}>
          <Select
            value={sex}
            onChange={(e) => onSexChange(e.target.value as AdministrativeSex | '')}
          >
            <option value="">{t('fields.sexUnset')}</option>
            {SEXES.map((option) => (
              <option key={option} value={option}>
                {t(`sex.${option}`)}
              </option>
            ))}
          </Select>
        </Field>
        {DEMOGRAPHIC_FIELDS.map((field) => (
          <Field key={field} label={t(`fields.${field}`)}>
            <Input
              placeholder={t('demographics.placeholder')}
              value={content[field] ?? ''}
              onChange={(e) => onContentChange(field, e.target.value)}
            />
          </Field>
        ))}
      </div>
    </>
  )
}
