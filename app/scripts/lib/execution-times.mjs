// One rule from docs/guidelines/coding-guidelines.md, held here rather than at review: **how long something took
// is not written down.** A run's duration describes one machine, one load and one day. Nothing re-measures it, so
// it keeps its authority long after it has stopped being true — and a timeout, a cost decision or a trap reads
// just as well without it. The decision records in docs/adr/ are the exception: they are dated by construction
// and never edited, so a figure there shows its age.
//
// **Narrow on purpose.** A configured or specified duration is a fact about the code — `timeout-minutes: 30`, a
// 30-second bind timeout, `~100ms` batching, a `< 5ms` jitter target — and must pass. So this reads only the
// shapes that can only be a recorded run:
//   - `measured mean`
//   - a minutes-and-seconds figure (`4m01s`, `7m03`, `1h14m10s`)
//   - a duration straight after a timing verb (`took 12s`, `ran in 3.5s`, `measured ~52s`, `averaging 41s`)
//   - an approximate seconds figure (`~52s`), seconds only so `~100ms` stays a configuration
// Anything else that records a time is left to review. A configured duration that happens to match is reworded,
// never exempted: an allow-list is where a gate's meaning goes to erode.
//
// Markdown is read with fenced blocks and code spans blanked, so an example command or a config line passes;
// code is read through its comments only, with the same reader as comment-narration.mjs.

import { commentLines } from './comment-narration.mjs'

const SHAPES = [
  { name: 'measured mean', pattern: /\bmeasured mean\b/gi },
  { name: 'minutes and seconds', pattern: /\b\d+h\d+m\d+s?\b|\b\d+m\d+s?\b/g },
  {
    name: 'a duration after a timing verb',
    pattern:
      /\b(?:took|ran(?: in)?|runs? in|measured(?: at)?|averag\w+|mean of)\s+(?:\*\*)?~?\d+(?:\.\d+)?\s?(?:ms|s|m|seconds|minutes)\b/gi,
  },
  { name: 'approximate seconds', pattern: /~\d+(?:\.\d+)?s\b/g },
]

/** Directories whose documents are dated records, written once and never edited. */
const DATED_RECORDS = ['docs/adr/']

/** Fenced blocks and code spans blanked, keeping every line so reported line numbers still hold. */
function markdownProse(text) {
  const blankSpans = (line) => line.replace(/`[^`]*`/g, (span) => ' '.repeat(span.length))
  let fenced = false
  return text.split(/\r?\n/).map((line) => {
    if (/^\s*(```|~~~)/.test(line)) {
      fenced = !fenced
      return ''
    }
    return fenced ? '' : blankSpans(line)
  })
}

function readableLines(file) {
  if (file.name.endsWith('.md')) {
    return markdownProse(file.text).map((text, index) => ({ line: index + 1, text }))
  }
  return commentLines(file.name, file.text).map(({ line, text }) => ({
    line,
    text: text.replace(/`[^`]*`/g, (span) => ' '.repeat(span.length)),
  }))
}

/**
 * Every recorded execution time in `files`, as `path:line: "text" (shape)` failures.
 *
 * `files` are `{ name, text }` with repo-relative POSIX paths. Markdown under a dated-record directory is skipped.
 */
export function findExecutionTimes(files) {
  const failures = []
  for (const file of files) {
    if (DATED_RECORDS.some((dir) => file.name.startsWith(dir))) {
      continue
    }
    for (const { line, text } of readableLines(file)) {
      for (const shape of SHAPES) {
        for (const match of text.matchAll(shape.pattern)) {
          failures.push(`${file.name}:${line}: "${match[0]}" (${shape.name})`)
        }
      }
    }
  }
  return failures
}
