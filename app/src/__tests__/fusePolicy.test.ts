import { describe, it, expect } from 'vitest'
import { FUSE_POLICY, fuseMismatches } from '../../scripts/lib/fusePolicy.mjs'

// The Electron fuses the packaged executable must carry, and the comparison package.ps1 runs against the binary it
// just built. Read back from the artefact rather than trusted from package.json: electron-builder flips them at
// package time, and a config key it ignores — or a renamed one — would ship an executable with every fuse at its
// permissive default and a config that still reads correctly.

// @electron/fuses' wire states: '0' disabled, '1' enabled.
const DISABLE = 48
const ENABLE = 49

/** The wire index of each fuse, as @electron/fuses' FuseV1Options numbers them. */
const NAMES = [
  'RunAsNode',
  'EnableCookieEncryption',
  'EnableNodeOptionsEnvironmentVariable',
  'EnableNodeCliInspectArguments',
  'EnableEmbeddedAsarIntegrityValidation',
  'OnlyLoadAppFromAsar',
  'LoadBrowserProcessSpecificV8Snapshot',
  'GrantFileProtocolExtraPrivileges',
  'WasmTrapHandlers',
]

/** A wire matching the policy, written out from the decisions rather than read back from FUSE_POLICY. */
const conforming = () => ({
  version: '1',
  0: DISABLE, // RunAsNode — the executable is not a Node runtime
  1: ENABLE, // EnableCookieEncryption
  2: DISABLE, // EnableNodeOptionsEnvironmentVariable — NODE_OPTIONS cannot inject code
  3: ENABLE, // EnableNodeCliInspectArguments — kept: Playwright drives the packaged app through the inspector
  4: ENABLE, // EnableEmbeddedAsarIntegrityValidation
  5: ENABLE, // OnlyLoadAppFromAsar
  6: DISABLE, // LoadBrowserProcessSpecificV8Snapshot — unused
  7: ENABLE, // GrantFileProtocolExtraPrivileges — kept: the page loads module scripts over file://
  8: ENABLE, // WasmTrapHandlers — kept: Electron's default, explicit bounds checks would guard nothing more
})

describe('the fuse policy', () => {
  it('decides every fuse this Electron has', () => {
    expect(Object.keys(FUSE_POLICY).sort()).toEqual([...NAMES].sort())
  })

  it('passes a binary that carries it', () => {
    expect(fuseMismatches(conforming(), NAMES)).toEqual([])
  })

  it('names each fuse that differs, and how', () => {
    const wire = { ...conforming(), 0: ENABLE, 2: ENABLE }

    expect(fuseMismatches(wire, NAMES)).toEqual([
      'RunAsNode is enabled, but the policy says disabled',
      'EnableNodeOptionsEnvironmentVariable is enabled, but the policy says disabled',
    ])
  })

  it('refuses a fuse the policy has not decided — a newer Electron adds them', () => {
    const wire = { ...conforming(), 9: ENABLE }

    expect(fuseMismatches(wire, [...NAMES, 'SomeFuseAddedLater'])).toEqual([
      'SomeFuseAddedLater is not in the policy — decide it in scripts/lib/fusePolicy.mjs',
    ])
  })

  it('refuses a fuse on the wire that the library cannot name, rather than skipping it', () => {
    const wire = { ...conforming(), 9: ENABLE }

    expect(fuseMismatches(wire, NAMES)).toEqual([
      'fuse 9 is on the wire but @electron/fuses does not name it — update it, then decide the fuse here',
    ])
  })

  it('refuses a state that is neither enabled nor disabled', () => {
    const wire = { ...conforming(), 5: 114 }

    expect(fuseMismatches(wire, NAMES)).toEqual([
      'OnlyLoadAppFromAsar is in state 114, but the policy says enabled',
    ])
  })
})
