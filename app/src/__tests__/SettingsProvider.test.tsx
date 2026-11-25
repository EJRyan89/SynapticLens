import { StrictMode, type ReactNode } from 'react'
import { act, renderHook } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import '../i18n/index.js'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'
import { useSettings } from '../settings/settingsContext.js'
import { DEFAULT_SETTINGS } from '../settings/settingsDefaults.js'
import { dismissNotice, getNotices } from '../shared/appNotices.js'

// What the settings provider does with a stored value it cannot use. The Electron road keeps the file aside in the
// main process (settingsStore.cjs); this is the renderer's half — starting from defaults, saying so, and not
// overwriting a file the user never replaced.

const wrapper = ({ children }: { children: ReactNode }) => (
  <SettingsProvider>{children}</SettingsProvider>
)
const strictWrapper = ({ children }: { children: ReactNode }) => (
  <StrictMode>
    <SettingsProvider>{children}</SettingsProvider>
  </StrictMode>
)

const STORAGE_KEY = 'synapticlens.settings'

beforeEach(() => {
  localStorage.clear()
  vi.spyOn(console, 'error').mockImplementation(() => {})
})
afterEach(() => {
  vi.restoreAllMocks()
  delete window.synapticLens
  act(() => {
    for (const notice of getNotices()) dismissNotice(notice.id)
  })
})

describe('SettingsProvider reading', () => {
  it('starts from defaults, says so and reports it when the stored JSON is malformed', () => {
    localStorage.setItem(STORAGE_KEY, '{ not valid json')

    const { result } = renderHook(() => useSettings(), { wrapper })

    expect(result.current.settings).toEqual(DEFAULT_SETTINGS)
    expect(getNotices()).toEqual([expect.objectContaining({ kind: 'settingsNotRead' })])
    expect(console.error).toHaveBeenCalledWith(
      expect.stringContaining('reading settings failed'),
      expect.anything(),
    )
  })

  it('leaves the malformed text in storage until the user changes something', () => {
    // Writing the defaults back on mount would replace a file the user never chose to replace.
    localStorage.setItem(STORAGE_KEY, '{ not valid json')

    const { result } = renderHook(() => useSettings(), { wrapper })
    expect(localStorage.getItem(STORAGE_KEY)).toBe('{ not valid json')

    act(() => result.current.setTheme('dark'))
    expect(JSON.parse(localStorage.getItem(STORAGE_KEY)!).common.theme).toBe('dark')
  })

  it('says so when the Electron bridge cannot be read', () => {
    window.synapticLens = {
      getSettingsSync: () => {
        throw new Error('ipc gone')
      },
    } as unknown as Window['synapticLens']

    const { result } = renderHook(() => useSettings(), { wrapper })

    expect(result.current.settings).toEqual(DEFAULT_SETTINGS)
    expect(getNotices()).toEqual([
      expect.objectContaining({ kind: 'settingsNotRead', detail: 'ipc gone' }),
    ])
  })

  it('does not accept settings written under another version', () => {
    // The stamp is checked rather than ignored, so a file from a build whose settings meant something else is not
    // read as if it meant this one.
    localStorage.setItem(
      STORAGE_KEY,
      JSON.stringify({
        ...DEFAULT_SETTINGS,
        version: 3,
        common: { ...DEFAULT_SETTINGS.common, theme: 'dark' },
      }),
    )

    const { result } = renderHook(() => useSettings(), { wrapper })

    expect(result.current.theme).toBe('system')
    expect(getNotices()).toEqual([expect.objectContaining({ kind: 'settingsNotRead' })])
  })

  it('raises nothing for a stored file that is fine, or for none at all', () => {
    renderHook(() => useSettings(), { wrapper })
    expect(getNotices()).toEqual([])

    localStorage.setItem(STORAGE_KEY, JSON.stringify({ version: 1, common: { theme: 'dark' } }))
    const { result } = renderHook(() => useSettings(), { wrapper })

    expect(result.current.theme).toBe('dark')
    expect(getNotices()).toEqual([])
  })
})

describe('SettingsProvider saving', () => {
  const bridge = () => {
    const saveSettings = vi.fn(() => Promise.resolve({}))
    window.synapticLens = {
      getSettingsSync: () => ({}),
      saveSettings,
    } as unknown as Window['synapticLens']
    return saveSettings
  }

  it('saves nothing on mount, even under StrictMode, which runs mount effects twice', () => {
    // A skip-the-first-render flag would pass the first run and save on the second, writing the hydrated defaults
    // over a file the user never replaced.
    const saveSettings = bridge()

    renderHook(() => useSettings(), { wrapper: strictWrapper })

    expect(saveSettings).not.toHaveBeenCalled()
  })

  it('saves once per change under StrictMode, which runs a state updater twice', () => {
    // A save made from inside the updater is made twice.
    const saveSettings = bridge()
    const { result } = renderHook(() => useSettings(), { wrapper: strictWrapper })

    act(() => result.current.setTheme('dark'))
    expect(saveSettings).toHaveBeenCalledTimes(1)
    expect(saveSettings).toHaveBeenLastCalledWith(
      expect.objectContaining({ common: expect.objectContaining({ theme: 'dark' }) }),
    )

    act(() => result.current.setLanguage('en'))
    act(() => result.current.set('hl7.fieldPathNotation', 'dash'))
    expect(saveSettings).toHaveBeenCalledTimes(3)
  })

  it('saves a replaced theme set once as well', () => {
    const saveSettings = bridge()
    const { result } = renderHook(() => useSettings(), { wrapper: strictWrapper })

    act(() => result.current.setCustomTheme({ base: 'light', overrides: {} }))

    expect(saveSettings).toHaveBeenCalledTimes(1)
  })
})
