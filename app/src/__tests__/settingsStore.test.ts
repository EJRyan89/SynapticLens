// @vitest-environment node
import { describe, it, expect, beforeAll, beforeEach, afterEach } from 'vitest'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import store from '../../electron/settingsStore.cjs'

// createStores reaches ESM electron-store through a dynamic import(), and whatever calls it first pays for
// resolving it. **That cost belongs to a hook sized for it, not to whichever test happens to run first.** Warm, it
// is small. Cold it is several times larger, and the gate always takes the cold path: it runs this suite
// immediately after `npm ci`, the same path eslintI18nRule.test.ts is sized for. Inside the full parallel suite
// with coverage on, that pushed the first test past the suite default, failing a test with nothing wrong with it,
// while the file passed on its own. Paying the import once here keeps every test on the suite default, so a
// genuine hang in one still fails fast. The hook's own timeout is generous for the same reason eslintI18nRule's
// is: a hang still fails, just later.
const COLD_IMPORT_TIMEOUT_MS = 60_000

beforeAll(async () => {
  const warm = fs.mkdtempSync(path.join(os.tmpdir(), 'sl-settings-warm-'))
  try {
    await store.createStores({ cwd: warm })
  } finally {
    fs.rmSync(warm, { recursive: true, force: true })
  }
}, COLD_IMPORT_TIMEOUT_MS)

// Exercises the electron-store-backed settings/session stores in plain Node (no Electron) via the `cwd`
// option — the reason createStores takes `cwd`. Each test gets a throwaway config dir.
let dir: string
beforeEach(() => {
  dir = fs.mkdtempSync(path.join(os.tmpdir(), 'sl-settings-'))
})
afterEach(() => {
  fs.rmSync(dir, { recursive: true, force: true })
})

describe('settingsStore (electron-store)', () => {
  it('seeds defaults for a fresh profile', async () => {
    const { settings, session } = await store.createStores({ cwd: dir })
    expect(settings.store).toEqual(store.SETTINGS_DEFAULTS)
    expect(session.store).toEqual(store.SESSION_DEFAULTS)
  })

  it('fills the machine-dependent libraryPath default', async () => {
    const { settings } = await store.createStores({ cwd: dir, libraryPath: '/data/messages' })
    expect(settings.get('hl7.simulator.libraryPath')).toBe('/data/messages')
  })

  it('seeds the default feed columns and persists a customised subset', async () => {
    const first = await store.createStores({ cwd: dir })
    // Fresh install: both feeds start with their default *visible* column set — which is not every column,
    // since 'messageTime' and 'receiver' are registered but opt out of being shown by default.
    expect(first.settings.get('hl7.simulator.feedColumns')).toEqual([
      'time',
      'sender',
      'controlId',
      'type',
      'bytes',
      'ack',
    ])
    expect(first.settings.get('hl7.receiver.feedColumns')).toEqual([
      'time',
      'sender',
      'controlId',
      'type',
      'bytes',
      'ack',
    ])

    first.settings.set('hl7.simulator.feedColumns', ['ack', 'time'])
    const second = await store.createStores({ cwd: dir })
    expect(second.settings.get('hl7.simulator.feedColumns')).toEqual(['ack', 'time'])
  })

  it('defaults the opt-in UI-persistence toggles to off', async () => {
    const { settings } = await store.createStores({ cwd: dir })
    expect(settings.get('common.restoreTabsOnLaunch')).toBe(false)
    expect(settings.get('common.persistFeedSplit')).toBe(false)
  })

  it('persists a change across store instances on the same cwd', async () => {
    const first = await store.createStores({ cwd: dir })
    first.settings.set('common.theme', 'dark')

    const second = await store.createStores({ cwd: dir })
    expect(second.settings.get('common.theme')).toBe('dark')
    expect(second.settings.get('common.language')).toBe('en') // untouched default survives
  })

  it('has nothing set aside for a fresh profile', async () => {
    const { setAside } = await store.createStores({ cwd: dir })
    expect(setAside).toEqual([])
  })

  describe('a file it cannot use is kept, never deleted', () => {
    const keptFiles = (name: string) =>
      fs.readdirSync(dir).filter((f) => f.startsWith(`${name}.json.corrupt-`))

    it.each([
      ['settings', 'common.theme', 'system'],
      ['session', 'activeIndex', -1],
    ])(
      'keeps an unparsable %s.json aside, byte for byte, and starts from defaults',
      async (name, key, fallback) => {
        const original = '{ not valid json'
        fs.writeFileSync(path.join(dir, `${name}.json`), original)

        const stores = await store.createStores({ cwd: dir })

        const kept = keptFiles(name)
        expect(kept).toHaveLength(1)
        expect(fs.readFileSync(path.join(dir, kept[0]!), 'utf8')).toBe(original)
        expect(stores[name as 'settings' | 'session'].get(key)).toBe(fallback)
        expect(stores.setAside).toEqual([
          {
            what: name,
            keptAs: path.join(dir, kept[0]!),
            reason: expect.stringContaining('JSON'),
          },
        ])
      },
    )

    it('keeps a file written under another settings version aside', async () => {
      const original = JSON.stringify({ ...store.SETTINGS_DEFAULTS, version: 3 })
      fs.writeFileSync(path.join(dir, 'settings.json'), original)

      const { settings, setAside } = await store.createStores({ cwd: dir })

      const kept = keptFiles('settings')
      expect(kept).toHaveLength(1)
      expect(fs.readFileSync(path.join(dir, kept[0]!), 'utf8')).toBe(original)
      expect(settings.get('version')).toBe(1)
      expect(setAside).toEqual([
        expect.objectContaining({ what: 'settings', reason: expect.stringContaining('version') }),
      ])
    })

    it('keeps a file with a wrongly typed value aside', async () => {
      fs.writeFileSync(path.join(dir, 'settings.json'), JSON.stringify({ common: { theme: 5 } }))

      const { settings, setAside } = await store.createStores({ cwd: dir })

      expect(keptFiles('settings')).toHaveLength(1)
      expect(settings.get('common.theme')).toBe('system')
      expect(setAside).toEqual([
        expect.objectContaining({
          what: 'settings',
          reason: expect.stringContaining('Config schema violation'),
        }),
      ])
    })

    it('reports both files when both are unusable', async () => {
      fs.writeFileSync(path.join(dir, 'settings.json'), '{')
      fs.writeFileSync(path.join(dir, 'session.json'), '[')

      const { setAside } = await store.createStores({ cwd: dir })

      expect(setAside.map((s) => s.what)).toEqual(['settings', 'session'])
    })

    it('accepts the partial file a hand-seeded profile has, unchanged', async () => {
      // The smoke fixture seeds the version and a partial `hl7`; electron-store merges its defaults over the top
      // shallowly. A schema demanding every key would keep such a file aside and the fixture would start from
      // defaults without anyone seeing why.
      const seeded = {
        version: 1,
        hl7: {
          standard: { version: 'V26', profiles: [{ profileId: 'iti-common' }] },
          simulator: { libraryPath: '/data/messages' },
        },
      }
      fs.writeFileSync(path.join(dir, 'settings.json'), JSON.stringify(seeded))

      const { settings, setAside } = await store.createStores({ cwd: dir })

      expect(setAside).toEqual([])
      expect(keptFiles('settings')).toEqual([])
      expect(settings.get('hl7.standard.profiles')).toEqual([{ profileId: 'iti-common' }])
      expect(settings.get('hl7.simulator.libraryPath')).toBe('/data/messages')
    })

    it('refuses a wrongly shaped write, so the failed save reaches the window', async () => {
      const { settings } = await store.createStores({ cwd: dir })

      expect(() => {
        settings.store = { ...store.SETTINGS_DEFAULTS, common: 'dark' }
      }).toThrow(/Config schema violation/)
      expect(settings.get('common.theme')).toBe('system')
    })

    it('does not mistake any other failure for a bad file', async () => {
      // A path that is a file rather than a folder cannot hold a store. That is not the user's data being
      // wrong, so nothing is renamed and the failure is left to startupFailure.
      const blocker = path.join(dir, 'blocker')
      fs.writeFileSync(blocker, 'x')

      await expect(store.createStores({ cwd: blocker })).rejects.toThrow()
      expect(fs.readdirSync(dir)).toEqual(['blocker'])
    })
  })

  it('clear() empties the session back to defaults', async () => {
    const { session } = await store.createStores({ cwd: dir })
    session.set('tabs', [{ type: 'Simulator', displayName: 'Sim 1' }])
    session.clear()
    expect(session.store).toEqual(store.SESSION_DEFAULTS)
  })
})
