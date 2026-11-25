// Fails (exit 1) when the packaged executable's Electron fuses differ from scripts/lib/fusePolicy.mjs. See that
// module for why the binary is read back rather than the config trusted.
//
// Run by scripts/package.ps1 after electron-builder, with the packaged executable (or the .app bundle on macOS).
import { FuseV1Options, getCurrentFuseWire } from '@electron/fuses'
import { fuseMismatches } from './lib/fusePolicy.mjs'

const target = process.argv[2]
if (!target) {
  console.error('Usage: node scripts/verify-fuses.mjs <packaged executable or .app bundle>')
  process.exit(2)
}

// FuseV1Options is a numeric TypeScript enum, so it maps both ways; the numeric keys are the wire indices.
const names = Object.keys(FuseV1Options)
  .filter((key) => /^\d+$/.test(key))
  .sort((a, b) => Number(a) - Number(b))
  .map((index) => FuseV1Options[index])

const failures = fuseMismatches(await getCurrentFuseWire(target), names)
if (failures.length > 0) {
  console.error(`Fuse check failed — ${target} does not carry the fuse policy:`)
  for (const failure of failures) console.error(`  ${failure}`)
  process.exit(1)
}
console.log(`Fuse check passed — ${target} carries the fuse policy (${names.length} fuses).`)
