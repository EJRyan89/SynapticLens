// One rule, stated in docs/guidelines/coding-guidelines.md: **a tracked file holding a NUL byte is declared
// `binary` in .gitattributes.** Git calls a file binary when it finds a NUL, and from then on shows no diff of
// it, so a change to it goes unreviewed; the repository's own text checks skip it for the same reason
// (check-issue-refs.mjs reads past anything with a NUL). A NUL in a source file is a raw control character that
// should have been written as an escape. A NUL in an undeclared file type is a binary nobody said was one.
//
// Stricter than git, which looks only at a file's first 8000 bytes: a NUL anywhere counts, so one late in a long
// file cannot leave the file text to git and invisible to the checks that skip binaries.

/**
 * Every file holding a NUL byte that `.gitattributes` does not declare binary, as `path: NUL byte at offset N`
 * failures, where N is the first NUL.
 */
export function findUndeclaredBinaries(files) {
  const failures = []
  for (const { name, bytes, declaredBinary } of files) {
    if (declaredBinary) continue
    const at = bytes.indexOf(0)
    if (at >= 0) failures.push(`${name}: NUL byte at offset ${at}`)
  }
  return failures
}
