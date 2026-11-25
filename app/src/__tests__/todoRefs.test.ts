import { describe, it, expect } from 'vitest'
import { TODO_REF_EXEMPTIONS, findTodoRefViolations } from '../../scripts/lib/todo-refs.mjs'

// The rule this guards: nothing in the repo may point a reader at TODO.md, the retired local backlog that no
// clone contains. It went unenforced long enough for design.md to end a receiver note with "see the note in
// TODO.md", which every gate passed. The check itself is a `git grep` in check-doc-refs.mjs; what is unit-tested
// here is the decision it makes about each hit, and the upkeep of the exemption list.

const EXEMPT = { 'docs/rules.md': 'states the rule, so it has to name the file' } as const

describe('findTodoRefViolations', () => {
  it('passes a hit in a file that is exempt', () => {
    const failures = findTodoRefViolations({
      hits: [{ file: 'docs/rules.md', line: 12 }],
      exemptions: EXEMPT,
    })

    expect(failures).toEqual([])
  })

  it('fails a hit anywhere else, naming the file and the line', () => {
    const failures = findTodoRefViolations({
      hits: [
        { file: 'docs/rules.md', line: 12 },
        { file: 'docs/reference/design.md', line: 661 },
      ],
      exemptions: EXEMPT,
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('docs/reference/design.md:661')
  })

  it('reports every offending line, not just the first in a file', () => {
    const failures = findTodoRefViolations({
      hits: [
        { file: 'docs/rules.md', line: 12 },
        { file: 'src/Receiver.cs', line: 40 },
        { file: 'src/Receiver.cs', line: 91 },
      ],
      exemptions: EXEMPT,
    })

    expect(failures).toHaveLength(2)
  })

  // A stale exemption is the failure mode an allow-list invites: the doc stops naming the file, the entry stays,
  // and the list slowly becomes a place to hide rather than a countable set.
  it('fails an exemption that no longer matches anything', () => {
    const failures = findTodoRefViolations({ hits: [], exemptions: EXEMPT })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('drop the entry')
  })

  it('gives every shipped exemption a reason', () => {
    for (const [file, reason] of Object.entries(TODO_REF_EXEMPTIONS)) {
      expect(reason, file).not.toBe('')
      expect(typeof reason, file).toBe('string')
    }

    expect(Object.keys(TODO_REF_EXEMPTIONS).length).toBeGreaterThan(0)
  })
})
