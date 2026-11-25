// Keeps `scripts/check.ps1`'s failure-evidence machinery from being removed or quietly weakened.
//
// **Why this needs a guard at all.** All three mechanisms only run when something has already gone wrong, so
// none of them is exercised by a green run — and a green run is every run that anybody watches. Delete the
// capture and the gate stays green forever while the next unreproducible failure throws its diagnosis away
// again, which is the exact position three TODO items spent weeks in.
//
// The assertions are about *shape*, not behaviour: PowerShell has no test framework here and adding one would
// be a second mechanism for the same job. That limitation is real and this file does not paper over it — what
// it catches is removal and the one substitution that looks harmless and is not.

/** Whole-line comments removed, so prose *about* a mechanism cannot stand in for the mechanism. */
function withoutComments(scriptText) {
  return scriptText
    .split(/\r?\n/)
    .filter((line) => !/^\s*#/.test(line))
    .join('\n')
}

/** The body of a named function, up to the next top-level `function`. */
function functionBody(source, name) {
  const start = source.search(new RegExp(`^function\\s+${name}\\s*\\{`, 'm'))
  if (start === -1) {
    return null
  }
  const rest = source.slice(start)
  const next = rest.slice(1).search(/^function\s+\w/m)
  return next === -1 ? rest : rest.slice(0, next + 1)
}

/**
 * Every way `check.ps1` has stopped keeping its own evidence, as `message` strings. Empty means intact.
 *
 * `scriptText` is the raw contents of `scripts/check.ps1`.
 */
export function findEvidenceDrift(scriptText) {
  const source = withoutComments(scriptText)
  const failures = []

  // 1. A failing step's output is written to a file. Without this the only record is terminal scrollback, and
  //    two investigations have already died because a re-run was clean and the first run's output was gone.
  if (!/Tee-Object\s+-FilePath/.test(source)) {
    failures.push(
      'no `Tee-Object -FilePath` in check.ps1: a failing step no longer writes its output anywhere, so an ' +
        'unreproducible failure leaves nothing behind.',
    )
  }

  // 2. **The merge is `2>&1`, never `*>&1`, and this is the substitution worth a guard of its own.** Measured
  //    2026-09-22: merging every stream drags `Write-Host` into the pipeline as an `InformationRecord`, which
  //    strips the colour from all 43 steps and interleaves stdout and stderr out of order. It looks like the
  //    more thorough choice and is strictly worse, so it is exactly what a later edit would reach for.
  if (/&\s*\$Command\s*\*>&1/.test(source)) {
    failures.push(
      'check.ps1 captures a step with `*>&1`: that merges Write-Host into the pipeline, losing colour on ' +
        'every step and scrambling stdout/stderr ordering. Use `2>&1`.',
    )
  }
  if (!/&\s*\$Command\s*2>&1/.test(source)) {
    failures.push(
      'check.ps1 no longer captures the step command with `2>&1`, so native stdout and stderr — which is ' +
        'nearly all of what a gate produces — are absent from the log.',
    )
  }

  // 3. The node pool is emptied before the backend group's first check, so a run never builds through nodes
  //    another checkout left alive, holding handles on its `obj/` content.
  const backend = functionBody(source, 'Invoke-Backend')
  if (backend === null) {
    failures.push(
      'check.ps1 has no Invoke-Backend function, so the backend group cannot be inspected.',
    )
  } else {
    const shutdown = backend.search(/dotnet\s+build-server\s+shutdown/)
    const firstCheck = backend.search(/Invoke-Step\s+'restore \(locked\)'/)
    if (shutdown === -1) {
      failures.push(
        'the backend group no longer runs `dotnet build-server shutdown`, so each run inherits whatever ' +
          'MSBuild nodes the last one left alive, still holding handles on generated `obj/` content.',
      )
    } else if (firstCheck !== -1 && shutdown > firstCheck) {
      failures.push(
        'the backend group runs `dotnet build-server shutdown` after its first check rather than before it, ' +
          'so the run it is meant to isolate has already started.',
      )
    }

    // 4. The steps that meet corrupted build artifacts carry the diagnosis that names them. Without it the
    //    only clue is an MSB4018 naming a project the branch never touched.
    //
    //    **Each step is cut out before it is searched**, rather than matched with a lazy `[\s\S]*?-OnFailure`
    //    from its name. That reads correctly and is not: with `build (Release)`'s own `-OnFailure` deleted the
    //    match simply runs on into the *next* step's, and the guard reports the script intact. It did exactly
    //    that on the first run of this file's own test.
    const calls = backend.split(/(?=Invoke-Step\b)/)
    for (const step of ['build (Release)', 'test (with coverage)']) {
      const call = calls.find((c) => c.startsWith(`Invoke-Step '${step}'`))
      if (call === undefined) {
        failures.push(
          `the backend group no longer has a '${step}' step, so nothing diagnoses a failed build.`,
        )
      } else if (!/-OnFailure/.test(call)) {
        failures.push(
          `the backend group's '${step}' step has no -OnFailure diagnosis, so zero-filled build artifacts ` +
            'read as a compile error again.',
        )
      }
    }
  }

  return failures
}
