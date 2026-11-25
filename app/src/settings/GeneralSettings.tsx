import { useTranslation } from 'react-i18next'
import { useSettings, type Theme, type Language, type LandingLayout } from './settingsContext.js'
import { PSEUDO_LOCALE_ENABLED } from '../i18n/index.js'
import { Field, Select, SegmentedControl, type SegmentedOption } from '../shared/ui'
import { Section, CheckboxWithHint } from './SettingsSection.jsx'
import { LANDING_LAYOUT } from './settingsPaths.js'

const LANDING_LAYOUTS: { value: LandingLayout; labelKey: string }[] = [
  { value: 'cards', labelKey: 'landingLayouts.cards' },
  { value: 'cardsAndRecent', labelKey: 'landingLayouts.cardsAndRecent' },
]

// `title` is a per-option tooltip, for a note that only qualifies that one choice (rather than the whole
// section, which uses Section's `description`). Labels resolve at render — these hold keys, not prose.
const THEME_KEYS: { value: Theme; labelKey: string; hintKey?: string }[] = [
  { value: 'light', labelKey: 'themes.light' },
  { value: 'dark', labelKey: 'themes.dark' },
  { value: 'system', labelKey: 'themes.system', hintKey: 'systemHint' },
  { value: 'custom', labelKey: 'themes.custom', hintKey: 'customHint' },
]

// The pseudo-locale is a dev-only QA aid (see PSEUDO_LOCALE_ENABLED) — Vite drops this entry, and with it
// the whole Language section while English is the only real locale, from production builds.
const LANGS: { value: Language; labelKey: string }[] = [
  { value: 'en', labelKey: 'languages.en' },
  ...(PSEUDO_LOCALE_ENABLED ? [{ value: 'en-XA' as Language, labelKey: 'languages.pseudo' }] : []),
]

/** General node: app-wide settings (the `common` node). */
export function GeneralSettings() {
  const {
    get,
    set,
    theme,
    setTheme,
    language,
    setLanguage,
    restoreTabsOnLaunch,
    setRestoreTabsOnLaunch,
  } = useSettings()
  const { t } = useTranslation('settings')
  // i18n-keys: themes.light themes.dark themes.system themes.custom systemHint customHint languages.en languages.pseudo
  const themeOptions: SegmentedOption<Theme>[] = THEME_KEYS.map(({ value, labelKey, hintKey }) => ({
    value,
    label: t(labelKey),
    title: hintKey ? t(hintKey) : undefined,
  }))

  return (
    <>
      <Section title={t('sections.appearance')}>
        <div>
          <div className="text-sm text-muted mb-2">{t('theme')}</div>
          <SegmentedControl
            label={t('theme')}
            options={themeOptions}
            value={theme}
            onChange={setTheme}
          />
        </div>
      </Section>

      {/* Nothing to choose while English is the only locale — the section appears once a second one exists. */}
      {LANGS.length > 1 && (
        <Section
          title={t('sections.language')}
          // The hint explains pseudo mode, so it only applies while that dev-only option is offered.
          description={PSEUDO_LOCALE_ENABLED ? t('languageHint') : undefined}
        >
          <Field label={t('language')}>
            <Select
              aria-label={t('language')}
              data-testid="language"
              value={language}
              onChange={(e) => setLanguage(e.target.value as Language)}
            >
              {LANGS.map(({ value, labelKey }) => (
                <option key={value} value={value}>
                  {t(labelKey)}
                </option>
              ))}
            </Select>
          </Field>
        </Section>
      )}

      <Section title={t('sections.landing')} description={t('landingHint')}>
        {/* i18n-keys: landingLayouts.cards landingLayouts.cardsAndRecent */}
        <SegmentedControl
          label={t('landingLayout')}
          options={LANDING_LAYOUTS.map(({ value, labelKey }) => ({
            value,
            label: t(labelKey),
            testId: `landing-${value}`,
          }))}
          value={get(LANDING_LAYOUT, 'cardsAndRecent') as LandingLayout}
          onChange={(v) => set(LANDING_LAYOUT, v)}
        />
      </Section>

      <Section title={t('sections.session')}>
        <CheckboxWithHint
          label={t('restoreTabs')}
          hint={t('restoreTabsHint')}
          checked={restoreTabsOnLaunch}
          onChange={setRestoreTabsOnLaunch}
        />
        <CheckboxWithHint
          label={t('persistSplit')}
          hint={t('persistSplitHint')}
          checked={get('common.persistFeedSplit', false) as boolean}
          onChange={(v) => set('common.persistFeedSplit', v)}
        />
      </Section>
    </>
  )
}
