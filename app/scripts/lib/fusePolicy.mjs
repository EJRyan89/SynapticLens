// The Electron fuses the packaged executable must carry, and the comparison against what it actually carries.
//
// package.json's `build.electronFuses` is what electron-builder flips; this is the independent statement of what the
// result must be, and `scripts/verify-fuses.mjs` reads the built binary back against it. Two copies on purpose: a
// key electron-builder ignores, or one renamed by an upgrade, would ship every fuse at its permissive default while
// the config still read correctly — and only reading the artefact can tell.
//
// Every fuse this Electron has is decided here, so a newer Electron that adds one fails packaging until someone
// decides it. Each fuse kept at its permissive setting says why beside it.

/** Whether each fuse must be enabled. */
export const FUSE_POLICY = {
  // The executable is not a Node runtime: ELECTRON_RUN_AS_NODE=1 would otherwise make it a signed-looking script host.
  RunAsNode: false,
  EnableCookieEncryption: true,
  // NODE_OPTIONS cannot inject code into the main process.
  EnableNodeOptionsEnvironmentVariable: false,
  // Kept enabled: Playwright drives the packaged app through the Node inspector, and disabling this would blind the
  // smoke suite to the artefact users run.
  EnableNodeCliInspectArguments: true,
  EnableEmbeddedAsarIntegrityValidation: true,
  OnlyLoadAppFromAsar: true,
  LoadBrowserProcessSpecificV8Snapshot: false,
  // Kept enabled: the built page loads its module scripts over file://, which needs these privileges. Serving it from
  // a custom protocol is the way to turn this off.
  GrantFileProtocolExtraPrivileges: true,
  // Kept enabled, Electron's default: V8 catches an out-of-bounds WebAssembly memory access with a signal handler.
  // Disabled, it bounds-checks every access explicitly instead, which is slower and guards nothing the trap does not.
  WasmTrapHandlers: true,
}

// @electron/fuses' wire states: the ASCII digits '0' and '1'.
const DISABLE = 48
const ENABLE = 49

/**
 * Every way a fuse wire differs from the policy, as sentences; empty when it matches.
 *
 * @param {Record<string, unknown>} wire What `getCurrentFuseWire` returned: wire index → state.
 * @param {string[]} names Each wire index's fuse name, as `FuseV1Options` numbers them.
 */
export function fuseMismatches(wire, names) {
  const failures = []
  names.forEach((name, index) => {
    const state = wire[index]
    if (state === undefined) return
    if (!(name in FUSE_POLICY)) {
      failures.push(`${name} is not in the policy — decide it in scripts/lib/fusePolicy.mjs`)
      return
    }
    const want = FUSE_POLICY[name] ? 'enabled' : 'disabled'
    const have = state === ENABLE ? 'enabled' : state === DISABLE ? 'disabled' : null
    if (have === null) failures.push(`${name} is in state ${state}, but the policy says ${want}`)
    else if (have !== want) failures.push(`${name} is ${have}, but the policy says ${want}`)
  })
  // A wire longer than the names is a binary carrying fuses this @electron/fuses predates. Walking the names alone
  // would pass it, since a fuse with no name is never compared — so an Electron upgrade would add a fuse unnoticed
  // whenever the library lagged it.
  for (const key of Object.keys(wire)) {
    if (/^\d+$/.test(key) && Number(key) >= names.length) {
      failures.push(
        `fuse ${key} is on the wire but @electron/fuses does not name it — update it, then decide the fuse here`,
      )
    }
  }
  return failures
}
