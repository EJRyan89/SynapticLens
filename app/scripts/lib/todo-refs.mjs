// One rule, stated in docs/guidelines/code-review.md: **nothing tracked may point a reader at `TODO.md`**. The
// backlog is GitHub Issues, and `TODO.md` is a retired local file that no clone contains, so a doc or a comment
// that defers to it leaves the reader at a dead end while every gate stays green. The name outlives the file in
// habits — an agent's memory, a runtime's instructions — which is where a new pointer to it would come from.
//
// The exemptions are the files that *state* the rule. Each carries its reason here, and an exemption that stops
// matching is itself a failure — a stale exception is the kind of thing that turns a countable list into a place
// to hide.

/** Tracked files allowed to name `TODO.md`, each with the reason it has to. */
export const TODO_REF_EXEMPTIONS = Object.freeze({
  'docs/guidelines/code-review.md': 'the review trap itself',
  // The guard itself, which cannot state the rule without naming the file the rule is about. Exempt by
  // construction rather than by judgement.
  'app/scripts/check-doc-refs.mjs': 'runs the check, and its header says what the check is',
  'app/scripts/lib/todo-refs.mjs': 'this file',
  'app/scripts/lib/todo-refs.d.mts': 'its declared types',
  'app/src/__tests__/todoRefs.test.ts': 'its test',
})

/**
 * Tracked references to `TODO.md` that break the rule, as human-readable failures.
 */
export function findTodoRefViolations(input) {
  const exemptions = input.exemptions ?? TODO_REF_EXEMPTIONS
  const failures = []
  const matched = new Set()

  for (const hit of input.hits) {
    // git reports POSIX paths on every platform, so a hit path compares directly against a key here.
    const file = hit.file
    if (Object.hasOwn(exemptions, file)) {
      matched.add(file)
      continue
    }
    failures.push(
      `${file}:${hit.line}: names TODO.md — a retired local file no clone has; state the fact here`,
    )
  }

  for (const [file, reason] of Object.entries(exemptions)) {
    if (!matched.has(file)) {
      failures.push(
        `${file}: exempt from the TODO.md rule ("${reason}") but no longer names it — drop the entry`,
      )
    }
  }

  return failures
}
