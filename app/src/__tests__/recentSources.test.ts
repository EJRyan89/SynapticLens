import { describe, it, expect, vi, beforeEach } from 'vitest'

vi.mock('../api/http.js', () => ({
  Api: {
    listLibrary: vi.fn(),
    importFromFile: vi.fn(() => Promise.resolve({ templateId: 'tpl-9' })),
  },
}))

import { Api } from '../api/http.js'
import { hl7LibrarySection } from '../workspace/recentSources.js'
import { DEFAULT_HL7_STANDARD } from '../settings/settingsContext.js'

type LibraryFile = Awaited<ReturnType<typeof Api.listLibrary>>[number]

const file = (fileName: string, modifiedUtc: string, sizeBytes = 2048): LibraryFile =>
  ({ fileName, filePath: `C:\\lib\\${fileName}`, sizeBytes, modifiedUtc }) as LibraryFile

const run = () => hl7LibrarySection('C:\\lib', DEFAULT_HL7_STANDARD)()

beforeEach(() => {
  vi.clearAllMocks()
  vi.mocked(Api.importFromFile).mockResolvedValue({ templateId: 'tpl-9' } as Awaited<
    ReturnType<typeof Api.importFromFile>
  >)
})

describe('hl7LibrarySection', () => {
  /**
   * The guard the Landing tests cannot provide. They drive a *fake* provider on purpose — that is what proves
   * the page is protocol-agnostic — which leaves the real provider's own behaviour untested unless it is tested
   * here. Reverting the catch to report an empty list passed all 334 renderer tests before this existed.
   */
  it('reports a library it could not read as a failure, not as an empty list', async () => {
    vi.mocked(Api.listLibrary).mockRejectedValueOnce(new Error('ENOENT'))

    const section = await run()

    expect(section?.error).toBe(true)
    expect(section?.items).toEqual([])
  })

  it('reports a genuinely empty library as empty, not as a failure', async () => {
    vi.mocked(Api.listLibrary).mockResolvedValueOnce([])

    const section = await run()

    expect(section?.error).toBe(false)
    expect(section?.items).toEqual([])
  })

  /** No folder configured is not an empty folder — the section stays away entirely. */
  it('contributes nothing when no library folder is set', async () => {
    expect(await hl7LibrarySection('', DEFAULT_HL7_STANDARD)()).toBeNull()
    expect(Api.listLibrary).not.toHaveBeenCalled()
  })

  it('offers the most recently modified first, capped', async () => {
    vi.mocked(Api.listLibrary).mockResolvedValueOnce([
      file('old.hl7', '2026-01-01T00:00:00Z'),
      file('newest.hl7', '2026-08-01T00:00:00Z'),
      file('middle.hl7', '2026-05-01T00:00:00Z'),
      ...Array.from({ length: 8 }, (_, i) => file(`bulk-${i}.hl7`, '2020-01-01T00:00:00Z')),
    ])

    const section = await run()

    expect(section?.items[0].label).toBe('newest.hl7')
    expect(section?.items[1].label).toBe('middle.hl7')
    // Capped rather than listing a whole folder — the library browser is the tool for that.
    expect(section?.items.length).toBeLessThanOrEqual(6)
  })

  /**
   * Size and age leave as keys and params, never as English: this module is `.ts`, where neither i18n gate reads
   * prose, so text composed here would reach every language unchanged.
   */
  it('describes each item by size and age as keys the page translates', async () => {
    vi.useFakeTimers({ now: new Date('2026-08-10T12:00:00Z'), toFake: ['Date'] })
    try {
      vi.mocked(Api.listLibrary).mockResolvedValueOnce([
        file('fresh.hl7', '2026-08-10T12:00:00Z', 512),
        file('minutes.hl7', '2026-08-10T11:55:00Z', 2048),
        file('hours.hl7', '2026-08-10T09:00:00Z', 3 * 1024 * 1024),
        file('days.hl7', '2026-08-08T12:00:00Z', 1024 * 1024 + 512 * 1024),
      ])

      const details = (await run())!.items.map((item) => item.detail)

      expect(details).toEqual([
        [{ key: 'landing.size.bytes', params: { value: 512 } }, { key: 'landing.age.justNow' }],
        [
          { key: 'landing.size.kilobytes', params: { value: 2 } },
          { key: 'landing.age.minutes', params: { count: 5 } },
        ],
        [
          { key: 'landing.size.megabytes', params: { value: '3.0' } },
          { key: 'landing.age.hours', params: { count: 3 } },
        ],
        [
          { key: 'landing.size.megabytes', params: { value: '1.5' } },
          { key: 'landing.age.days', params: { count: 2 } },
        ],
      ])
    } finally {
      vi.useRealTimers()
    }
  })

  /**
   * A file can be replayed or checked, and says so. The import is deferred to `resolve` rather than done while
   * listing: registering every file on sight would fill the shared source library with things merely looked at.
   */
  it('lets each item be opened as a Simulator or a Validator, importing only on demand', async () => {
    vi.mocked(Api.listLibrary).mockResolvedValueOnce([file('adt.hl7', '2026-08-01T00:00:00Z')])

    const section = await run()
    const item = section!.items[0]

    expect(item.openIn.map((a) => a.type)).toEqual(['Simulator', 'Validator'])
    expect(Api.importFromFile).not.toHaveBeenCalled()

    await expect(item.openIn[0].resolve()).resolves.toBe('tpl-9')
    expect(Api.importFromFile).toHaveBeenCalledWith('C:\\lib\\adt.hl7', DEFAULT_HL7_STANDARD)
  })
})
