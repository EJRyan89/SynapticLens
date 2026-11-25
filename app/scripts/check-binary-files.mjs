// Fails (exit 1) when a tracked file holds a NUL byte and .gitattributes does not declare it binary. See
// app/scripts/lib/binary-files.mjs for the rule and why.
//
// Run via `npm run docs:check`.
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findUndeclaredBinaries } from './lib/binary-files.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const git = (args, input) =>
  execFileSync('git', args, { cwd: repoRoot, encoding: 'utf8', input, maxBuffer: 64 * 1024 * 1024 })

// The same list check-issue-refs.mjs reads: build output and installed packages stay out by construction, and a
// new file is held to the rule before it is committed rather than after.
const names = git(['ls-files', '-z', '--cached', '--others', '--exclude-standard'])
  .split('\0')
  .filter(Boolean)

// `binary` is the macro .gitattributes uses (`-diff -merge -text`), and check-attr reports it as `set` on a file it
// covers. With -z the output is path, attribute, value, each NUL-terminated.
const attrs = git(['check-attr', '-z', '--stdin', 'binary'], names.join('\0')).split('\0')
const declared = new Set()
for (let i = 0; i + 2 < attrs.length; i += 3) {
  if (attrs[i + 2] === 'set') declared.add(attrs[i])
}

const files = names.map((name) => ({
  name,
  bytes: readFileSync(join(repoRoot, name)),
  declaredBinary: declared.has(name),
}))
const failures = findUndeclaredBinaries(files)

if (failures.length > 0) {
  console.error(
    `Binary file check failed — ${failures.length} file(s) hold a NUL byte without being declared binary, so git ` +
      'shows no diff of them and the text checks skip them. Write the character as an escape, or declare the ' +
      'file type `binary` in .gitattributes:',
  )
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  process.exit(1)
}
console.log(
  `Binary file check passed — ${files.length} files, ${declared.size} declared binary, no NUL anywhere else.`,
)
