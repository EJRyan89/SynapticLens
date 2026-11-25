// Keeps every file the duplication scan is meant to read inside the size limits jscpd applies to it.
//
// **jscpd skips a file over its limits silently.** It defaults to 1,000 lines and 100 KB per file, reports
// nothing for a file it passes over, and counts the skipped file as neither clean nor duplicated — so the gate
// stays green for exactly the files big enough to be likeliest to hold a copy. `Hl7Validator.cs` sat past both
// defaults unscanned, and the first family moved out of it arrived carrying two clones nobody had been shown.
//
// **So the limits must be stated, not defaulted.** A limit that is only jscpd's default is invisible in the
// config, and an invisible limit is the one nobody raises when a file grows past it. A missing key is a failure
// here rather than a fallback to the default, for the same reason.
//
// **Formats are mapped to extensions here, and an unmapped format fails.** jscpd reads `format` as language
// names; the guard needs extensions to find the files. A format added to the config without a mapping would
// otherwise be a set of files this guard never measures — the same silent skip, one level up.

/** The extensions jscpd reads for each format name this repository's config uses. */
const EXTENSIONS_BY_FORMAT = {
  csharp: ['.cs'],
  typescript: ['.ts', '.mts', '.cts'],
  tsx: ['.tsx'],
  javascript: ['.js', '.mjs', '.cjs'],
  jsx: ['.jsx'],
  css: ['.css'],
}

// `bytes`' units, which is what jscpd parses `maxSize` with: binary multiples, case-insensitive, optional space.
const SIZE = /^(\d+(?:\.\d+)?)\s*(b|kb|mb|gb)?$/i
const MULTIPLIERS = { b: 1, kb: 1024, mb: 1024 ** 2, gb: 1024 ** 3 }

/** A `maxSize` value in bytes, or `null` when it is not a size jscpd would read. */
export function parseSize(value) {
  if (typeof value === 'number') {
    return value
  }

  const match = SIZE.exec(String(value ?? '').trim())
  return match ? Number(match[1]) * MULTIPLIERS[(match[2] ?? 'b').toLowerCase()] : null
}

/**
 * The roots `npm run duplication` hands jscpd, read from that script so the guard measures what the scan reads.
 * `null` when the script names none — a guard with no roots would measure nothing and pass.
 *
 * On the command line rather than in `.jscpd.json`'s `path` because jscpd resolves a configured path to an
 * absolute one, and on Windows the backslashed result is a glob that matches no file: the scan reads nothing
 * and reports no clones.
 */
export function readScanRoots(packageJsonText) {
  const script = JSON.parse(packageJsonText).scripts?.duplication ?? ''
  const args = /\bjscpd\b(.*)$/.exec(script)?.[1].trim().split(/\s+/) ?? []
  const roots = args.filter((arg) => arg.length > 0 && !arg.startsWith('-'))
  return roots.length > 0 ? roots : null
}

/**
 * What the guard needs from `.jscpd.json`: the extensions the formats imply, the ignore globs and the two
 * limits. `problems` lists anything missing or unreadable; the rest is only meaningful when it is empty.
 */
export function readScanConfig(configText) {
  const config = JSON.parse(configText)
  const problems = []

  if (config.maxLines === undefined) {
    problems.push(
      '.jscpd.json states no "maxLines", so jscpd skips any file over its default 1,000 lines.',
    )
  }

  const maxSize = config.maxSize === undefined ? undefined : parseSize(config.maxSize)
  if (config.maxSize === undefined) {
    problems.push(
      '.jscpd.json states no "maxSize", so jscpd skips any file over its default 100 KB.',
    )
  } else if (maxSize === null) {
    problems.push(
      `.jscpd.json's "maxSize" is "${config.maxSize}", which is not a size this guard can read.`,
    )
  }

  const extensions = []
  for (const format of config.format ?? []) {
    const mapped = EXTENSIONS_BY_FORMAT[format]
    if (mapped) {
      extensions.push(...mapped)
    } else {
      problems.push(
        `.jscpd.json scans format "${format}", which this guard has no extensions for — add them.`,
      )
    }
  }

  return {
    problems,
    extensions,
    ignore: config.ignore ?? [],
    maxLines: config.maxLines,
    maxSize,
  }
}

/**
 * The files among `files` that jscpd would skip under `limits`, as human-readable failures. Each file is
 * `{ path, lines, bytes }`, already filtered to what the scan reads.
 */
export function findFilesBeyondLimits({ maxLines, maxSize }, files) {
  const failures = []
  for (const file of files) {
    if (file.lines > maxLines) {
      failures.push(
        `${file.path} is ${file.lines} lines, over maxLines ${maxLines}: jscpd would skip it.`,
      )
    }

    if (file.bytes > maxSize) {
      failures.push(
        `${file.path} is ${file.bytes} bytes, over maxSize ${maxSize}: jscpd would skip it.`,
      )
    }
  }

  return failures
}
