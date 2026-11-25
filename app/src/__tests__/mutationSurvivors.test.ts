import { describe, it, expect } from 'vitest'
import {
  changedLinesFromPatch,
  selectSurvivors,
  SURVIVOR_MARKER,
} from '../../scripts/lib/mutation-survivors.mjs'

// This decides which surviving mutants become inline pull-request comments. Its failure modes are both silent
// in CI and both cost a real run to discover:
//
//   * Comment on a line GitHub does not consider part of the diff and the API rejects the whole review with a
//     422 — survivors sit in changed *files*, not necessarily on changed *lines*, so most of them cannot be
//     inlined at all. That split is the main thing asserted below.
//   * Post without a cap and a broad change buries its own review under a hundred comments, which is the
//     "unproductive mutants train the reader to ignore the tool" failure this feature exists to avoid.

const REPO = 'C:\\repo'

/** A minimal report in Stryker's shape: files keyed by absolute path, each with a `mutants` array. */
const report = (mutants: object[]) => ({
  files: { [`${REPO}\\src\\Core\\Validator.cs`]: { mutants } },
})

const mutant = (line: number, status = 'Survived') => ({
  id: String(line),
  mutatorName: 'String mutation',
  replacement: '""',
  status,
  location: { start: { line, column: 1 }, end: { line, column: 20 } },
})

describe('changedLinesFromPatch', () => {
  it('counts context lines as well as added ones', () => {
    // A survivor usually sits on a line the change surrounds rather than one it added. Counting only `+`
    // would discard most of the postable set and read as "nothing to comment on".
    const patch = ['@@ -10,3 +10,4 @@', ' context', '+added', ' context', ' context'].join('\n')

    expect(changedLinesFromPatch(patch)).toEqual([10, 11, 12, 13])
  })

  it('does not advance the new-side counter for a removed line', () => {
    const patch = ['@@ -10,3 +10,2 @@', ' keep', '-gone', ' keep'].join('\n')

    expect(changedLinesFromPatch(patch)).toEqual([10, 11])
  })

  it('ignores the no-newline marker, which advances nothing', () => {
    // Miscounting this shifts every line after it by one — an off-by-one that would land comments on the
    // wrong lines rather than failing outright.
    const patch = ['@@ -1,2 +1,2 @@', ' a', '-b', '\\ No newline at end of file', '+b'].join('\n')

    expect(changedLinesFromPatch(patch)).toEqual([1, 2])
  })

  it('handles several hunks and a single-line hunk header', () => {
    const patch = ['@@ -1,1 +1 @@', '+one', '@@ -50,2 +80,2 @@', ' fifty', '+eighty-one'].join('\n')

    expect(changedLinesFromPatch(patch)).toEqual([1, 80, 81])
  })

  it('treats a missing patch as no commentable lines', () => {
    // A binary or renamed-only file arrives from the API with no `patch` at all.
    expect(changedLinesFromPatch(undefined)).toEqual([])
  })
})

describe('selectSurvivors', () => {
  it('inlines a survivor that sits on a changed line', () => {
    const result = selectSurvivors({
      report: report([mutant(10)]),
      repoRoot: REPO,
      changedLines: { 'src/Core/Validator.cs': [10] },
    })

    expect(result.inline).toHaveLength(1)
    const [comment] = result.inline
    // Repo-relative and POSIX: the report carries absolute Windows paths, the GitHub API wants neither.
    expect(comment.path).toBe('src/Core/Validator.cs')
    expect(comment.line).toBe(10)
    expect(comment.body).toContain('String mutation')
    expect(comment.body).toContain('""')
    // The marker is what lets a re-run recognise its own comments instead of posting them twice.
    expect(comment.body).toContain(SURVIVOR_MARKER)
  })

  it('summarises a survivor on an unchanged line, and never inlines it', () => {
    // The 422 case. Line 10 changed; the survivor is at 999 in the same file.
    const result = selectSurvivors({
      report: report([mutant(999)]),
      repoRoot: REPO,
      changedLines: { 'src/Core/Validator.cs': [10] },
    })

    expect(result.inline).toHaveLength(0)
    expect(result.summarised).toHaveLength(1)
    expect(result.summarised[0].line).toBe(999)
  })

  it('counts only survivors, ignoring every other status', () => {
    const result = selectSurvivors({
      report: report([
        mutant(10),
        mutant(11, 'Killed'),
        mutant(12, 'Ignored'),
        mutant(13, 'NoCoverage'),
      ]),
      repoRoot: REPO,
      changedLines: { 'src/Core/Validator.cs': [10, 11, 12, 13] },
    })

    expect(result.total).toBe(1)
    expect(result.inline).toHaveLength(1)
  })

  it('caps the inline comments and moves the remainder to the summary', () => {
    const lines = [1, 2, 3, 4, 5]
    const result = selectSurvivors({
      report: report(lines.map((l) => mutant(l))),
      repoRoot: REPO,
      changedLines: { 'src/Core/Validator.cs': lines },
      cap: 2,
    })

    expect(result.inline).toHaveLength(2)
    // The invariant that keeps an "…and N more" line honest: nothing is dropped, only moved.
    expect(result.inline.length + result.summarised.length).toBe(result.total)
    expect(result.total).toBe(5)
  })

  it('produces nothing when there are no survivors', () => {
    const result = selectSurvivors({
      report: report([mutant(10, 'Killed')]),
      repoRoot: REPO,
      changedLines: { 'src/Core/Validator.cs': [10] },
    })

    expect(result.total).toBe(0)
    expect(result.inline).toHaveLength(0)
    expect(result.summarised).toHaveLength(0)
  })

  it('summarises a survivor in a file the diff does not mention at all', () => {
    const result = selectSurvivors({
      report: report([mutant(10)]),
      repoRoot: REPO,
      changedLines: {},
    })

    expect(result.inline).toHaveLength(0)
    expect(result.summarised).toHaveLength(1)
  })
})
