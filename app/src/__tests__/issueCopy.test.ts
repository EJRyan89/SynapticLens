import { describe, it, expect } from 'vitest'
import {
  copyIssues,
  findPointers,
  prepareCopy,
  previewCopy,
  renderComment,
  renderIssue,
  rewriteText,
  selectIssues,
  type CopyState,
  type SourceIssue,
  type TargetRepository,
} from '../../scripts/lib/issue-copy.mjs'

// What this guards is a one-shot, irreversible copy into a public repository: the open issues are re-created there
// before this repository is deleted, so a reference the copy gets wrong cannot be fixed by reading the original.
// Its ways of being wrong are a number that names a different issue there, a pointer to something that no longer
// exists reaching the copy unnoticed, a notification sent to someone who never asked for one, and a run that
// stops partway and duplicates issues when it is started again.
//
// Every expectation is an independent literal: nothing here imports the strings under test.

const SOURCE = 'o/private'
const TARGET = 'o/public'

function issue(overrides: Partial<SourceIssue> & { number: number }): SourceIssue {
  return {
    title: `Title ${overrides.number}`,
    body: '',
    labels: [],
    author: 'someone',
    createdAt: '2026-09-25T20:17:36Z',
    isPullRequest: false,
    comments: [],
    ...overrides,
  }
}

const pointers = (text: string, copied: number[] = [], highestNumber = 500) =>
  findPointers(text, { copied: new Set(copied), highestNumber, sourceRepo: SOURCE })

describe('selectIssues', () => {
  it('keeps open issues oldest first, leaving out pull requests and scheduled-failure reports', () => {
    const selected = selectIssues([
      issue({ number: 30, createdAt: '2026-10-02T00:00:00Z' }),
      issue({ number: 12, createdAt: '2026-10-01T00:00:00Z' }),
      issue({ number: 20, createdAt: '2026-10-01T00:00:00Z' }),
      issue({ number: 25, createdAt: '2026-09-01T00:00:00Z', isPullRequest: true }),
      issue({ number: 26, createdAt: '2026-09-01T00:00:00Z', labels: ['ci', 'scheduled-failure'] }),
    ])
    expect(selected.map((i) => i.number)).toEqual([12, 20, 30])
  })
})

describe('findPointers', () => {
  it('flags a cited issue that is not being copied, and passes one that is', () => {
    expect(pointers('Covers D2, and depends on #200 and #182.', [182])).toEqual([
      { kind: 'not-copied', text: '#200' },
    ])
  })

  it('leaves alone what only looks like a citation', () => {
    // A message index below the two-digit floor, a colour, another repository's issue, and a number higher than
    // any item the source repository has.
    expect(
      pointers('message #3, colour `#374151`, upstream dotnet/runtime#12345, item #9999', [], 500),
    ).toEqual([])
  })

  it('flags a numbered decision record, in either form', () => {
    expect(pointers('Recorded in ADR-0016 and in docs/adr/0021-split.md.')).toEqual([
      { kind: 'decision-record', text: 'ADR-0016' },
      { kind: 'decision-record', text: 'docs/adr/0021' },
    ])
  })

  it('does not flag the word ADR without a number', () => {
    expect(pointers('That decision becomes an ADR.')).toEqual([])
  })

  it('flags a commit hash in backticks or after "at" or "commit"', () => {
    expect(pointers('on `main` at 1b401ce, API at `c7ba9c9`, and commit faf6fb01d.')).toEqual([
      { kind: 'commit', text: '1b401ce' },
      { kind: 'commit', text: 'c7ba9c9' },
      { kind: 'commit', text: 'faf6fb01d' },
    ])
  })

  it('does not take a hex word, a decimal number or a checksum for a commit', () => {
    const sha256 = 'a'.repeat(32) + '1'.repeat(32)
    expect(pointers(`set \`deadbeef\` at 1234567, checksum \`${sha256}\``)).toEqual([])
  })

  it('flags a task branch name', () => {
    expect(pointers('The branch `inv/electron45-diag` holds the instrumentation.')).toEqual([
      { kind: 'branch', text: 'inv/electron45-diag' },
    ])
  })

  it('does not take a path for a branch', () => {
    expect(pointers('See docs/reference/design.md and app/scripts/lib/fix.mjs.')).toEqual([])
  })

  it('flags a link into the source repository that the copy cannot rewrite', () => {
    expect(
      pointers(
        'See https://github.com/o/private/blob/main/README.md and https://github.com/O/Private/pull/9',
        [20],
      ),
    ).toEqual([
      { kind: 'link', text: 'https://github.com/o/private/blob/main/README.md' },
      { kind: 'link', text: 'https://github.com/O/Private/pull/9' },
    ])
  })

  it('passes a link to an issue that is being copied, which the rewrite carries across', () => {
    expect(pointers('See https://github.com/o/private/issues/20.', [20])).toEqual([])
  })
})

describe('rewriteText', () => {
  const map = new Map([
    [182, 1],
    [398, 35],
  ])

  it('rewrites a copied issue to its new number, in prose and in code alike', () => {
    expect(
      rewriteText('blocked on #182; ```\n"""request set for #398"""\n```', map, SOURCE, TARGET),
    ).toBe('blocked on #1; ```\n"""request set for #35"""\n```')
  })

  it('rewrites a link to a copied issue to the same issue in the target', () => {
    expect(
      rewriteText('https://github.com/o/private/issues/398#issuecomment-1', map, SOURCE, TARGET),
    ).toBe('https://github.com/o/public/issues/35#issuecomment-1')
  })

  it('maps each number once, so a new number that is also an old one is not rewritten again', () => {
    const chained = new Map([
      [12, 34],
      [34, 56],
    ])
    expect(rewriteText('#12 then #34', chained, SOURCE, TARGET)).toBe('#34 then #56')
  })

  it('leaves another repository and a number it does not map alone', () => {
    expect(rewriteText('dotnet/runtime#182 and #200', map, SOURCE, TARGET)).toBe(
      'dotnet/runtime#182 and #200',
    )
  })
})

describe('renderIssue and renderComment', () => {
  it('opens the body with who opened it and when, without mentioning them', () => {
    expect(
      renderIssue({ author: 'EJRyan89', createdAt: '2026-09-25T22:00:11Z', body: 'The need.' }),
    ).toBe(
      '_Copied from the private repository, where EJRyan89 opened it on 2026-09-25._\n\nThe need.',
    )
  })

  it('opens a comment with who wrote it and when, without mentioning them', () => {
    expect(
      renderComment({ author: 'EJRyan89', createdAt: '2026-10-11T07:47:49Z', body: 'Measured.' }),
    ).toBe('_EJRyan89 commented on 2026-10-11._\n\nMeasured.')
  })

  it('names an author whose account is gone rather than printing nothing', () => {
    expect(renderComment({ author: null, createdAt: '2026-10-11T07:47:49Z', body: 'x' })).toBe(
      '_A deleted account commented on 2026-10-11._\n\nx',
    )
  })

  it('never writes an @, so the copy notifies nobody', () => {
    const header = renderIssue({ author: 'a', createdAt: '2026-01-01T00:00:00Z', body: '' })
    expect(header).not.toContain('@')
  })
})

describe('prepareCopy', () => {
  const issues = [
    issue({ number: 190, body: 'Reading goes here; #398 tracks the fix.' }),
    issue({
      number: 198,
      body: 'Stage 0.',
      comments: [
        {
          author: 'a',
          createdAt: '2026-09-26T00:00:00Z',
          body: 'Run on the API at `c7ba9c9`; see #200.',
        },
      ],
    }),
    issue({ number: 398, createdAt: '2026-11-24T19:10:12Z' }),
  ]

  it('reports every pointer with the issue and the place it is in', () => {
    const prepared = prepareCopy({ issues, highestNumber: 403, sourceRepo: SOURCE })
    expect(prepared.problems).toEqual([
      '198 comment 1: commit c7ba9c9',
      '198 comment 1: not-copied #200',
    ])
  })

  it('applies an override before looking, so a pointer replaced by its fact is resolved', () => {
    const prepared = prepareCopy({
      issues,
      highestNumber: 403,
      sourceRepo: SOURCE,
      overrides: {
        '198': [
          { find: 'at `c7ba9c9`', replace: 'as it stood on 2026-09-26' },
          { find: '; see #200', replace: '' },
        ],
      },
    })
    expect(prepared.problems).toEqual([])
    expect(prepared.issues[1].comments[0].body).toBe('Run on the API as it stood on 2026-09-26.')
  })

  it('refuses an override that matches nothing, so a stale one cannot pass silently', () => {
    const prepared = prepareCopy({
      issues,
      highestNumber: 403,
      sourceRepo: SOURCE,
      overrides: {
        '198': [
          { find: 'not in the text', replace: 'x' },
          { find: '; see #200', replace: '' },
        ],
      },
    })
    expect(prepared.problems).toContain('198: override matches nothing: not in the text')
  })

  it('refuses an override for an issue that is not being copied', () => {
    const prepared = prepareCopy({
      issues: [issues[0], issues[2]],
      highestNumber: 403,
      sourceRepo: SOURCE,
      overrides: { '77': [{ find: 'x', replace: 'y' }] },
    })
    expect(prepared.problems).toEqual(['77: override for an issue that is not being copied'])
  })
})

describe('previewCopy', () => {
  it('shows what would be posted, with each new number as a placeholder, and needs no target', () => {
    const prepared = prepareCopy({
      issues: [
        issue({ number: 190, title: 'Re-measure', body: 'see #398', author: 'x' }),
        issue({
          number: 398,
          createdAt: '2026-11-24T19:10:12Z',
          comments: [{ author: 'y', createdAt: '2026-11-25T00:00:00Z', body: 'adds to #190' }],
        }),
      ],
      highestNumber: 403,
      sourceRepo: SOURCE,
    })
    expect(previewCopy(prepared, SOURCE)).toEqual([
      {
        number: 190,
        title: 'Re-measure',
        labels: [],
        body: '_Copied from the private repository, where x opened it on 2026-09-25._\n\nsee #<new:398>',
        comments: [],
      },
      {
        number: 398,
        title: 'Title 398',
        labels: [],
        body: '_Copied from the private repository, where someone opened it on 2026-11-24._',
        comments: ['_y commented on 2026-11-25._\n\nadds to #<new:190>'],
      },
    ])
  })
})

/** A target repository in memory, numbering from 1 as a new one does, whose `failAt`-th write fails once. */
function fakeTarget(labels: string[], failAt = 0) {
  let calls = 0
  let next = 1
  const issues = new Map<number, { title: string; body: string; labels: string[] }>()
  const comments: { number: number; body: string }[] = []
  const tick = () => {
    calls += 1
    if (calls === failAt) throw new Error('network down')
  }
  const target: TargetRepository = {
    listLabels: async () => labels,
    createIssue: async ({ title, body, labels: l }) => {
      tick()
      const number = next++
      issues.set(number, { title, body, labels: l })
      return number
    },
    updateIssue: async (number, { title, body }) => {
      tick()
      const existing = issues.get(number)!
      issues.set(number, { ...existing, title, body })
    },
    createComment: async (number, body) => {
      tick()
      comments.push({ number, body })
    },
  }
  return { target, issues, comments, writes: () => calls }
}

describe('copyIssues', () => {
  const source = [
    issue({ number: 190, labels: ['ci'], body: 'Reading goes here; #398 tracks the fix.' }),
    issue({
      number: 198,
      labels: ['backend'],
      createdAt: '2026-09-25T22:00:11Z',
      comments: [
        { author: 'a', createdAt: '2026-09-26T00:00:00Z', body: 'first' },
        { author: 'b', createdAt: '2026-09-27T00:00:00Z', body: 'second, after #190' },
      ],
    }),
    issue({
      number: 398,
      labels: ['ci'],
      createdAt: '2026-11-24T19:10:12Z',
      title: 'Follows #190',
    }),
  ]
  const prepared = () => prepareCopy({ issues: source, highestNumber: 403, sourceRepo: SOURCE })
  const run = (target: TargetRepository, state: CopyState) =>
    copyIssues({
      prepared: prepared(),
      target,
      state,
      saveState: () => {},
      sourceRepo: SOURCE,
      targetRepo: TARGET,
    })

  it('creates oldest first and resolves a reference to an issue created after the one citing it', async () => {
    const fake = fakeTarget(['ci', 'backend'])
    await run(fake.target, { issues: {} })
    expect([...fake.issues.entries()].map(([n, i]) => [n, i.title, i.labels])).toEqual([
      [1, 'Title 190', ['ci']],
      [2, 'Title 198', ['backend']],
      [3, 'Follows #1', ['ci']],
    ])
    expect(fake.issues.get(1)!.body).toBe(
      '_Copied from the private repository, where someone opened it on 2026-09-25._\n\n' +
        'Reading goes here; #3 tracks the fix.',
    )
    expect(fake.comments).toEqual([
      { number: 2, body: '_a commented on 2026-09-26._\n\nfirst' },
      { number: 2, body: '_b commented on 2026-09-27._\n\nsecond, after #1' },
    ])
  })

  it('resumes a run that stopped partway without creating or posting anything twice', async () => {
    // Three creates and two body updates succeed; the sixth write, the first comment, fails.
    const fake = fakeTarget(['ci', 'backend'], 6)
    const state: CopyState = { issues: {} }
    await expect(run(fake.target, state)).rejects.toThrow('network down')
    expect(state.issues['198']).toEqual({ number: 2, bodySet: true, commentsPosted: 0 })

    await run(fake.target, state)
    expect(fake.issues.size).toBe(3)
    expect(fake.comments.map((c) => c.body)).toEqual([
      '_a commented on 2026-09-26._\n\nfirst',
      '_b commented on 2026-09-27._\n\nsecond, after #1',
    ])
    expect(fake.issues.get(3)!.title).toBe('Follows #1')
    expect(state.issues['398']).toEqual({ number: 3, bodySet: true, commentsPosted: 0 })
  })

  it('refuses before writing anything when a label the copy needs is missing from the target', async () => {
    const fake = fakeTarget(['ci'])
    await expect(run(fake.target, { issues: {} })).rejects.toThrow('missing from o/public: backend')
    expect(fake.writes()).toBe(0)
  })

  it('refuses before writing anything while a pointer is unresolved', async () => {
    const fake = fakeTarget(['ci'])
    const unresolved = prepareCopy({
      issues: [issue({ number: 190, labels: ['ci'], body: 'see #200' })],
      highestNumber: 403,
      sourceRepo: SOURCE,
    })
    await expect(
      copyIssues({
        prepared: unresolved,
        target: fake.target,
        state: { issues: {} },
        saveState: () => {},
        sourceRepo: SOURCE,
        targetRepo: TARGET,
      }),
    ).rejects.toThrow('190 body: not-copied #200')
    expect(fake.writes()).toBe(0)
  })
})
