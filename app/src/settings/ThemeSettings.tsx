import { useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import {
  Button,
  ColorInput,
  Field,
  Input,
  ListButton,
  SegmentedControl,
  type SegmentedOption,
} from '../shared/ui'
import { Section } from './SettingsSection.jsx'
import { useSettings } from './settingsContext.js'
import { THEME_TOKEN_GROUPS, findContrastFailures } from '../shared/themeContrast.js'
import {
  DEFAULT_CUSTOM_THEME,
  MAX_THEME_NAME_LENGTH,
  mergePalette,
  parseThemeFile,
  readBasePalette,
  toThemeFile,
  type ThemeBase,
} from '../shared/themePalette.js'
import {
  addTheme,
  deleteTheme,
  duplicateTheme,
  renameTheme,
  selectTheme,
  type NamedCustomTheme,
} from '../shared/customThemes.js'
import { reportError } from '../shared/reportError.js'
import { raiseNotice, reasonOf } from '../shared/appNotices.js'

const BASES: ThemeBase[] = ['light', 'dark']

/** A file's name without its extension — what an imported theme is called when the file names nothing itself. */
const stemOf = (fileName: string) => fileName.replace(/\.[^.]*$/, '')

/**
 * The custom-palette editor.
 *
 * **The contrast report is the point of this panel, not a footnote.** A custom palette is never blocked for
 * failing AA — the person building one may need something the defaults do not offer, and `RENDERED_ON` is
 * deliberately conservative enough to name a pairing that does not occur in their layout. What the app owes
 * them instead is to be specific: which token, on which surface, at what ratio, updated as they type. Blocking
 * would make the app the arbiter of somebody else's accessibility needs; saying nothing would make it complicit.
 */
export function ThemeSettings() {
  const { customTheme, setCustomTheme, customThemeSet, setCustomThemeSet, theme, setTheme } =
    useSettings()
  const { t } = useTranslation('settings')
  const fileInput = useRef<HTMLInputElement>(null)
  const [rejected, setRejected] = useState<string[]>([])

  // A stored name is the user's; an empty one is shown in the reader's language rather than stored in the writer's.
  const displayName = (named: NamedCustomTheme) => named.name || t('themeEditor.untitled')

  // Read once per base rather than per render: it mounts a probe element to resolve the stylesheet's values,
  // and the base only changes when the user says so.
  const basePalette = useMemo(() => readBasePalette(customTheme.base), [customTheme.base])
  const merged = useMemo(
    () => mergePalette(basePalette, customTheme.overrides),
    [basePalette, customTheme.overrides],
  )
  const report = useMemo(() => findContrastFailures(merged), [merged])

  // Keyed by token so a row can show its own failures beneath it, rather than making the reader match a list
  // at the bottom of the panel against eighteen controls.
  const problems = useMemo(() => {
    const byToken = new Map<string, string[]>()
    for (const failure of report.failures) {
      const existing = byToken.get(failure.token) ?? []
      existing.push(
        t('themeEditor.contrastPair', {
          token: failure.token,
          background: failure.background,
          ratio: failure.ratio.toFixed(2),
        }),
      )
      byToken.set(failure.token, existing)
    }
    return byToken
  }, [report, t])

  const setToken = (token: string, hex: string) =>
    setCustomTheme({ ...customTheme, overrides: { ...customTheme.overrides, [token]: hex } })

  const resetToken = (token: string) => {
    // Removed rather than set back to the base's current value: an override frozen at today's base would stop
    // following it, which is the whole difference between "not overridden" and "the same colour".
    const rest = { ...customTheme.overrides }
    delete rest[token]
    setCustomTheme({ ...customTheme, overrides: rest })
  }

  const createTheme = () =>
    setCustomThemeSet(
      addTheme(customThemeSet, DEFAULT_CUSTOM_THEME, t('themeEditor.newName'), crypto.randomUUID()),
    )

  const copyTheme = () =>
    setCustomThemeSet(
      duplicateTheme(
        customThemeSet,
        customTheme.id,
        t('themeEditor.copyName', { name: displayName(customTheme) }),
        crypto.randomUUID(),
      ),
    )

  const removeTheme = () => {
    // Asked, because a palette is somebody's work and there is no undo. Same shape as deleting a library file.
    if (
      window.confirm &&
      !window.confirm(t('themeEditor.confirmDelete', { name: displayName(customTheme) }))
    ) {
      return
    }
    setCustomThemeSet(deleteTheme(customThemeSet, customTheme.id))
  }

  const exportTheme = () => {
    const name = displayName(customTheme)
    const contents = JSON.stringify(toThemeFile(customTheme, customTheme.name), null, 2)

    // Inside Electron the OS's own Save dialog, which lets the user choose where; in a plain browser (dev, and
    // the renderer's test path) a download, which browsers already reduce to a safe file name.
    const save = window.synapticLens?.saveThemeFile
    if (save) {
      // An export is the user handing their work to a file, so a write that failed is said on screen, not only
      // logged — otherwise the export looks done.
      save(name, contents).catch((err: unknown) => {
        reportError('saving the theme file failed', err)
        raiseNotice('themeNotSaved', reasonOf(err))
      })
      return
    }
    const url = URL.createObjectURL(new Blob([contents], { type: 'application/json' }))
    const anchor = document.createElement('a')
    anchor.href = url
    anchor.download = `${name}.json`
    anchor.click()
    URL.revokeObjectURL(url)
  }

  // Both transports end here, so the Open dialog and the file input cannot disagree about what an import does.
  // **An import adds a theme; it never overwrites one.** Replacing the palette on screen with a file's is the
  // surprising outcome, and the one that loses work.
  const importTheme = (text: string, fileName: string) => {
    const parsed = parseThemeFile(text)
    setRejected(parsed.rejected)
    if (!parsed.theme) return
    const name = parsed.name || stemOf(fileName)
    setCustomThemeSet(addTheme(customThemeSet, parsed.theme, name, crypto.randomUUID()))
  }

  const readThemeFile = async (read: () => Promise<{ fileName: string; text: string } | null>) => {
    try {
      const file = await read()
      if (file) importTheme(file.text, file.fileName)
    } catch (err: unknown) {
      reportError('reading the theme file failed', err)
      setRejected(['unreadable'])
    }
  }

  const startImport = () => {
    const open = window.synapticLens?.openThemeFile
    if (open) void readThemeFile(open)
    else fileInput.current?.click()
  }

  const baseOptions: SegmentedOption<ThemeBase>[] = BASES.map((value) => ({
    value,
    // i18n-keys: themes.light themes.dark
    label: t(`themes.${value}`),
  }))

  return (
    <>
      {/* Editing a palette that is not the one on screen is editing blind, and nothing else on this tab says
          so. An explicit switch rather than an implicit one: an edit should not change which theme the app is
          wearing without being asked. */}
      {theme !== 'custom' && (
        <Section title={t('themeEditor.inactiveTitle')} description={t('themeEditor.inactiveHint')}>
          <Button onClick={() => setTheme('custom')}>{t('themeEditor.activate')}</Button>
        </Section>
      )}

      <Section title={t('themeEditor.themesTitle')} description={t('themeEditor.themesHint')}>
        <div className="flex flex-col gap-1">
          {customThemeSet.themes.map((named) => (
            <ListButton
              key={named.id}
              selected={named.id === customTheme.id}
              onClick={() => setCustomThemeSet(selectTheme(customThemeSet, named.id))}
            >
              {displayName(named)}
            </ListButton>
          ))}
        </div>
        <Field label={t('themeEditor.name')}>
          <Input
            value={customTheme.name}
            maxLength={MAX_THEME_NAME_LENGTH}
            placeholder={t('themeEditor.untitled')}
            onChange={(e) =>
              setCustomThemeSet(renameTheme(customThemeSet, customTheme.id, e.target.value))
            }
          />
        </Field>
        <div className="flex items-center gap-2">
          <Button variant="secondary" size="sm" onClick={createTheme}>
            {t('themeEditor.new')}
          </Button>
          <Button variant="secondary" size="sm" onClick={copyTheme}>
            {t('themeEditor.duplicate')}
          </Button>
          <Button
            variant="secondary"
            size="sm"
            disabled={customThemeSet.themes.length <= 1}
            onClick={removeTheme}
          >
            {t('themeEditor.delete')}
          </Button>
        </div>
      </Section>

      <Section title={t('themeEditor.baseTitle')} description={t('themeEditor.baseHint')}>
        <SegmentedControl
          label={t('themeEditor.baseTitle')}
          options={baseOptions}
          value={customTheme.base}
          onChange={(base) => setCustomTheme({ ...customTheme, base })}
        />
      </Section>

      <Section title={t('themeEditor.contrastTitle')} description={t('themeEditor.contrastHint')}>
        {report.failures.length === 0 ? (
          <p className="text-xs text-ok">{t('themeEditor.contrastClear')}</p>
        ) : (
          <p className="text-xs text-err">
            {t('themeEditor.contrastFailing', { count: report.failures.length })}
          </p>
        )}
      </Section>

      {THEME_TOKEN_GROUPS.map((group) => (
        // i18n-keys: themeEditor.groups.surfaces themeEditor.groups.text themeEditor.groups.accent themeEditor.groups.status themeEditor.groups.syntax
        <Section key={group.id} title={t(`themeEditor.groups.${group.id}`)}>
          <div className="space-y-1.5">
            {group.tokens.map((token) => (
              <ColorInput
                key={token}
                token={token}
                value={customTheme.overrides[token] ?? ''}
                baseValue={basePalette.get(token) ?? ''}
                onChange={(hex) => setToken(token, hex)}
                onReset={() => resetToken(token)}
                resetLabel={t('themeEditor.reset')}
                problem={problems.get(token)?.join('  ')}
              />
            ))}
          </div>
        </Section>
      ))}

      <Section title={t('themeEditor.fileTitle')} description={t('themeEditor.fileHint')}>
        <div className="flex items-center gap-2">
          <Button variant="secondary" onClick={exportTheme}>
            {t('themeEditor.export')}
          </Button>
          <Button variant="secondary" onClick={startImport}>
            {t('themeEditor.import')}
          </Button>
          <input
            ref={fileInput}
            type="file"
            accept="application/json,.json"
            className="hidden"
            aria-label={t('themeEditor.import')}
            onChange={(e) => {
              const file = e.target.files?.[0]
              // Cleared so choosing the same file twice fires again — a re-import after an edit is exactly
              // the case somebody hits while working on a palette.
              e.target.value = ''
              if (file)
                void readThemeFile(async () => ({ fileName: file.name, text: await file.text() }))
            }}
          />
        </div>
        {rejected.length > 0 && (
          <p className="font-mono text-xs text-warn">
            {t('themeEditor.importRejected', { items: rejected.join(', ') })}
          </p>
        )}
      </Section>
    </>
  )
}
