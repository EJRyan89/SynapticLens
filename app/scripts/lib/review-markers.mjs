// One rule, stated in docs/README.md: **no document carries a hand-written review date.** `git log` already holds
// when a file last changed, and the line was no better evidence than that commit that a document had been
// reconciled against the code. What it did instead was grow into a changelog of its document, which the
// present-tense rule forbids, and conflict between any two changes to the same file, because every one of them
// rewrote it.
//
// Scoped to Markdown, because Markdown is the only place the line was ever written. A document that has to name
// the rule spells it without the leading underscore, which is what the pattern keys on.

const REVIEW_MARKER = /_last reviewed/i

/**
 * Every line of one document that carries a review date, as human-readable failures.
 */
export function findReviewMarkers(file, text) {
  const failures = []
  const lines = text.split(/\r?\n/)
  for (const [index, line] of lines.entries()) {
    if (REVIEW_MARKER.test(line)) {
      failures.push(
        `${file}:${index + 1}: carries a "Last reviewed" date — git log has when the file last changed; delete the line`,
      )
    }
  }
  return failures
}
