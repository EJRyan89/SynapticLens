import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import { ThemeSettings } from '../settings/ThemeSettings.jsx'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'
import { dismissNotice, getNotices } from '../shared/appNotices.js'

// jsdom has no layout engine, so `readBasePalette` resolves nothing and every base value is empty. That is the
// point of the panel taking its palette from a function rather than inlining one: what can be asserted here is
// the editing behaviour and the wiring, and the *colours* are verified in a browser, where a stylesheet exists.

const renderPanel = () =>
  render(
    <SettingsProvider>
      <ThemeSettings />
    </SettingsProvider>,
  )

const hexFieldFor = (token: string) =>
  screen.getByLabelText(`--${token}`, { selector: 'input[type="text"]' })

/** The panel edits a palette the app is not wearing until this is clicked; painting is what most cases assert. */
const activate = () => fireEvent.click(screen.getByRole('button', { name: 'Use this palette' }))

describe('the custom theme editor', () => {
  beforeEach(() => {
    localStorage.clear()
    document.documentElement.removeAttribute('style')
  })

  it('offers a control for every token in the palette', () => {
    renderPanel()

    // The groups come from THEME_TOKEN_GROUPS, which themeContrast.test.ts holds to the stylesheet — so this
    // count follows index.css rather than a number written here.
    expect(screen.getAllByRole('button', { name: /^Reset --/ })).toHaveLength(18)
    expect(hexFieldFor('bg')).toBeInTheDocument()
    expect(hexFieldFor('syntax-escape')).toBeInTheDocument()
  })

  it('records an override and paints it onto the document', () => {
    renderPanel()
    activate()

    fireEvent.change(hexFieldFor('err'), { target: { value: '#ff0000' } })

    expect(document.documentElement.style.getPropertyValue('--err')).toBe('#ff0000')
  })

  it('resets a token by removing the override, not by freezing the base value into it', () => {
    // The distinction that matters: a reset token must follow a later change of base, which it cannot do if
    // reset writes the base's current colour back as an override.
    renderPanel()
    activate()
    fireEvent.change(hexFieldFor('err'), { target: { value: '#ff0000' } })
    expect(document.documentElement.style.getPropertyValue('--err')).toBe('#ff0000')

    fireEvent.click(screen.getByRole('button', { name: 'Reset --err' }))

    expect(
      JSON.parse(localStorage.getItem('synapticlens.settings')!).common.customThemes[0].overrides,
    ).not.toHaveProperty('err')
  })

  it('leaves a half-typed colour uncommitted rather than painting it', () => {
    // A hex arrives one keystroke at a time, so most intermediate values are invalid. They must be held in the
    // field and kept out of the palette, not rejected per keystroke (which makes the field untypable).
    renderPanel()
    activate()

    fireEvent.change(hexFieldFor('err'), { target: { value: '#ff' } })

    expect(hexFieldFor('err')).toHaveValue('#ff')
    expect(document.documentElement.style.getPropertyValue('--err')).toBe('')
  })

  it('says the palette is clear when nothing fails', () => {
    // With no base palette resolvable in jsdom there is nothing to measure, so the report must not invent a
    // failure — a check that reports problems when handed no data is worse than one that reports none.
    renderPanel()

    expect(screen.getByText('Every pairing meets AA.')).toBeInTheDocument()
  })
})

// The theme list is `ListButton`s, which expose selection as `aria-pressed` — the only control on this panel that
// does, so `pressed` is what distinguishes a list entry from an action button.
const themeEntry = (name: string) => screen.getByRole('button', { name })
const selectedEntry = () => screen.getByRole('button', { pressed: true })
const listEntries = () =>
  screen.getAllByRole('button').filter((button) => button.hasAttribute('aria-pressed'))
const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))

describe('keeping several custom themes', () => {
  beforeEach(() => {
    localStorage.clear()
    document.documentElement.removeAttribute('style')
  })
  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('starts with one unnamed theme, selected', () => {
    renderPanel()

    expect(selectedEntry()).toHaveAccessibleName('Untitled theme')
  })

  it('adds a new theme and selects it', () => {
    renderPanel()

    click('New')

    expect(selectedEntry()).toHaveAccessibleName('New theme')
    expect(themeEntry('Untitled theme')).toHaveAttribute('aria-pressed', 'false')
  })

  it('edits only the selected theme, and paints whichever is selected', () => {
    renderPanel()
    activate()
    click('New')
    fireEvent.change(hexFieldFor('err'), { target: { value: '#ff0000' } })
    expect(document.documentElement.style.getPropertyValue('--err')).toBe('#ff0000')

    fireEvent.click(themeEntry('Untitled theme'))

    expect(hexFieldFor('err')).toHaveValue('')
    expect(document.documentElement.style.getPropertyValue('--err')).toBe('')
  })

  it('renames the selected theme from its name field', () => {
    renderPanel()

    fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'Night shift' } })

    expect(selectedEntry()).toHaveAccessibleName('Night shift')
  })

  it('duplicates the selected theme, overrides and all, and selects the copy', () => {
    renderPanel()
    fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'Night shift' } })
    fireEvent.change(hexFieldFor('err'), { target: { value: '#ff0000' } })

    click('Duplicate')

    expect(selectedEntry()).toHaveAccessibleName('Night shift (copy)')
    expect(hexFieldFor('err')).toHaveValue('#ff0000')
    expect(themeEntry('Night shift')).toBeInTheDocument()
  })

  it('will not delete the last theme', () => {
    renderPanel()

    expect(screen.getByRole('button', { name: 'Delete' })).toBeDisabled()
  })

  it('deletes the selected theme once the user confirms, and selects its neighbour', () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true)
    renderPanel()
    click('New')

    click('Delete')

    expect(confirm).toHaveBeenCalledWith(expect.stringContaining('New theme'))
    expect(screen.queryByRole('button', { name: 'New theme' })).toBeNull()
    expect(selectedEntry()).toHaveAccessibleName('Untitled theme')
  })

  it('keeps the theme when the user declines to delete it', () => {
    vi.spyOn(window, 'confirm').mockReturnValue(false)
    renderPanel()
    click('New')

    click('Delete')

    expect(selectedEntry()).toHaveAccessibleName('New theme')
  })
})

describe('theme files through the native dialogs', () => {
  beforeEach(() => {
    localStorage.clear()
    document.documentElement.removeAttribute('style')
  })
  afterEach(() => {
    // The bridge is a global: left behind, it would send every later test in this file down the Electron path.
    delete window.synapticLens
    vi.restoreAllMocks()
  })

  /** Only the two members these tests reach; the provider falls back to localStorage without the rest. */
  function installBridge(open: { fileName: string; text: string } | null = null) {
    const bridge = {
      saveThemeFile: vi.fn(async () => ({ saved: true })),
      openThemeFile: vi.fn(async () => open),
    }
    window.synapticLens = bridge as unknown as Window['synapticLens']
    return bridge
  }

  it('exports through the Save dialog, suggesting the theme name', async () => {
    const bridge = installBridge()
    renderPanel()
    fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'Night shift' } })

    click('Export…')

    await vi.waitFor(() => expect(bridge.saveThemeFile).toHaveBeenCalled())
    const [suggestedName, contents] = bridge.saveThemeFile.mock.calls[0] as unknown as [
      string,
      string,
    ]
    expect(suggestedName).toBe('Night shift')
    expect(JSON.parse(contents)).toMatchObject({
      synapticLensTheme: 1,
      name: 'Night shift',
      base: 'dark',
    })
  })

  it('says the theme file was not saved when the Save dialog’s write fails', async () => {
    // Exporting is the user handing their work to a file; a write that failed went only to the console, so the
    // export looked done.
    const bridge = installBridge()
    bridge.saveThemeFile.mockRejectedValueOnce(new Error('EACCES: permission denied'))
    renderPanel()

    click('Export…')

    await vi.waitFor(() =>
      expect(getNotices()).toEqual([
        expect.objectContaining({ kind: 'themeNotSaved', detail: 'EACCES: permission denied' }),
      ]),
    )
    for (const notice of getNotices()) dismissNotice(notice.id)
  })

  it('imports through the Open dialog as a new theme, named from the file', async () => {
    installBridge({
      fileName: 'Print friendly.json',
      text: JSON.stringify({ synapticLensTheme: 1, base: 'light', overrides: { err: '#ff0000' } }),
    })
    renderPanel()

    click('Import…')

    expect(
      await screen.findByRole('button', { name: 'Print friendly', pressed: true }),
    ).toBeInTheDocument()
    expect(hexFieldFor('err')).toHaveValue('#ff0000')
    expect(themeEntry('Untitled theme')).toBeInTheDocument()
  })

  it('prefers the name inside the file over the file name', async () => {
    installBridge({
      fileName: 'download (3).json',
      text: JSON.stringify({
        synapticLensTheme: 1,
        name: 'Night shift',
        base: 'dark',
        overrides: {},
      }),
    })
    renderPanel()

    click('Import…')

    expect(
      await screen.findByRole('button', { name: 'Night shift', pressed: true }),
    ).toBeInTheDocument()
  })

  it('adds nothing when the Open dialog is cancelled', async () => {
    const bridge = installBridge(null)
    renderPanel()

    click('Import…')

    await vi.waitFor(() => expect(bridge.openThemeFile).toHaveBeenCalled())
    expect(listEntries()).toHaveLength(1)
  })

  it('falls back to a browser download without the bridge', () => {
    // jsdom has no object URLs, so they are supplied here and put back afterwards: a static on `URL` is as global
    // as the bridge, and restoreAllMocks does not know about an assignment.
    const original = { create: URL.createObjectURL, revoke: URL.revokeObjectURL }
    const createObjectURL = vi.fn(() => 'blob:theme')
    URL.createObjectURL = createObjectURL
    URL.revokeObjectURL = vi.fn()
    const anchorClick = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})
    try {
      renderPanel()
      fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'Night shift' } })

      click('Export…')

      expect(createObjectURL).toHaveBeenCalled()
      expect((anchorClick.mock.contexts[0] as HTMLAnchorElement).download).toBe('Night shift.json')
    } finally {
      URL.createObjectURL = original.create
      URL.revokeObjectURL = original.revoke
    }
  })
})
