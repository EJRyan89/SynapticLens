import { describe, it, expect } from 'vitest'
import {
  findFilesBeyondLimits,
  parseSize,
  readScanConfig,
  readScanRoots,
} from '../../scripts/lib/jscpd-limits.mjs'

// The failure this guards against is a file the duplication scan silently skips: jscpd passes over anything past
// its limits without a word, which is how `Hl7Validator.cs` went unscanned while the gate stayed green.

/** A config stating everything the guard reads, with overrides for the case under test. */
const config = (overrides: Record<string, unknown> = {}) =>
  JSON.stringify({
    maxLines: 5000,
    maxSize: '500kb',
    format: ['csharp', 'typescript'],
    ignore: ['**/bin/**'],
    ...overrides,
  })

describe('parseSize', () => {
  it('reads the binary units jscpd reads maxSize with', () => {
    expect(parseSize('100kb')).toBe(102_400)
    expect(parseSize('1mb')).toBe(1_048_576)
    expect(parseSize('1.5 KB')).toBe(1536)
    expect(parseSize('512')).toBe(512)
    expect(parseSize(2048)).toBe(2048)
  })

  it('refuses a size it cannot read rather than guessing one', () => {
    expect(parseSize('lots')).toBeNull()
    expect(parseSize('10 furlongs')).toBeNull()
  })
})

describe('readScanRoots', () => {
  const packageJson = (duplication?: string) =>
    JSON.stringify({ scripts: duplication === undefined ? {} : { duplication } })

  it('reads the roots the duplication script hands jscpd', () => {
    expect(readScanRoots(packageJson('cd .. && jscpd src app/src'))).toEqual(['src', 'app/src'])
  })

  it('skips options, which are not roots', () => {
    expect(readScanRoots(packageJson('cd .. && jscpd --silent src'))).toEqual(['src'])
  })

  it('reports no roots rather than an empty list, since a guard with none would measure nothing and pass', () => {
    expect(readScanRoots(packageJson('cd .. && jscpd'))).toBeNull()
    expect(readScanRoots(packageJson())).toBeNull()
  })
})

describe('readScanConfig', () => {
  it('reads the extensions, ignores and limits a complete config states', () => {
    const scan = readScanConfig(config())

    expect(scan.problems).toEqual([])
    expect(scan.extensions).toEqual(['.cs', '.ts', '.mts', '.cts'])
    expect(scan.ignore).toEqual(['**/bin/**'])
    expect(scan.maxLines).toBe(5000)
    expect(scan.maxSize).toBe(512_000)
  })

  it('refuses to fall back to a default limit, since a default is the limit nobody sees', () => {
    const scan = readScanConfig(config({ maxLines: undefined, maxSize: undefined }))

    expect(scan.problems).toHaveLength(2)
    expect(scan.problems[0]).toContain('maxLines')
    expect(scan.problems[1]).toContain('maxSize')
  })

  it('reports a maxSize it cannot read', () => {
    expect(readScanConfig(config({ maxSize: 'huge' })).problems).toEqual([
      '.jscpd.json\'s "maxSize" is "huge", which is not a size this guard can read.',
    ])
  })

  it('fails on a format it has no extensions for, rather than measuring none of its files', () => {
    const scan = readScanConfig(config({ format: ['csharp', 'python'] }))

    expect(scan.problems).toEqual([
      '.jscpd.json scans format "python", which this guard has no extensions for — add them.',
    ])
    expect(scan.extensions).toEqual(['.cs'])
  })
})

describe('findFilesBeyondLimits', () => {
  const limits = { maxLines: 1000, maxSize: 102_400 }

  it('passes a file at exactly the limits, since jscpd skips only what is over them', () => {
    expect(
      findFilesBeyondLimits(limits, [{ path: 'src/A.cs', lines: 1000, bytes: 102_400 }]),
    ).toEqual([])
  })

  it('names a file over either limit, and says which', () => {
    expect(
      findFilesBeyondLimits(limits, [
        { path: 'src/Long.cs', lines: 1001, bytes: 10 },
        { path: 'src/Wide.cs', lines: 10, bytes: 102_401 },
        { path: 'src/Fine.cs', lines: 10, bytes: 10 },
      ]),
    ).toEqual([
      'src/Long.cs is 1001 lines, over maxLines 1000: jscpd would skip it.',
      'src/Wide.cs is 102401 bytes, over maxSize 102400: jscpd would skip it.',
    ])
  })

  it('reports both limits when a file is over both', () => {
    expect(
      findFilesBeyondLimits(limits, [{ path: 'src/Big.cs', lines: 2467, bytes: 133_000 }]),
    ).toHaveLength(2)
  })
})
