import { describe, it, expect } from 'vitest'
import { findUnpinnedActions } from '../../scripts/lib/action-pins.mjs'

// The repository setting refuses an unpinned action only once a run has started on GitHub; this rule refuses it
// before anything is pushed. Fixtures are synthetic and expectations are independent literals, so nothing here
// reads the real workflows and a test cannot agree with a mistake by sharing its source.

const SHA = '0123456789abcdef0123456789abcdef01234567'

const workflow = (...uses: string[]) =>
  ['jobs:', '  build:', '    steps:', ...uses.map((u) => '      - uses: ' + u)].join('\n')

describe('findUnpinnedActions', () => {
  it('accepts an action pinned to a full SHA with a full version comment', () => {
    expect(findUnpinnedActions(workflow(`actions/checkout@${SHA} # v7.0.1`), 'ci.yml')).toEqual([])
  })

  it('accepts a local action, which has no ref to pin', () => {
    expect(findUnpinnedActions(workflow('./.github/actions/setup'), 'ci.yml')).toEqual([])
  })

  it('accepts a uses: key on its own line inside a step', () => {
    const text = [
      'jobs:',
      '  build:',
      '    steps:',
      '      - name: Cache',
      `        uses: actions/cache@${SHA} # v6.1.0`,
    ].join('\n')
    expect(findUnpinnedActions(text, 'ci.yml')).toEqual([])
  })

  it('refuses a version tag, naming the file and the line', () => {
    expect(findUnpinnedActions(workflow('actions/checkout@v7'), 'ci.yml')).toEqual([
      'ci.yml:4  uses actions/checkout@v7 — not pinned to a commit SHA with a # vX.Y.Z comment',
    ])
  })

  it('refuses a SHA with no version comment', () => {
    expect(findUnpinnedActions(workflow(`actions/checkout@${SHA}`), 'ci.yml')).toHaveLength(1)
  })

  it('refuses a comment naming only a major, which stays true while the hash moves', () => {
    expect(findUnpinnedActions(workflow(`actions/checkout@${SHA} # v7`), 'ci.yml')).toHaveLength(1)
  })

  it('refuses an abbreviated SHA', () => {
    expect(
      findUnpinnedActions(workflow('actions/checkout@0123456789ab # v7.0.1'), 'ci.yml'),
    ).toHaveLength(1)
  })

  it('refuses a reference it does not recognise rather than passing it', () => {
    expect(findUnpinnedActions(workflow('docker://alpine:3.20'), 'ci.yml')).toHaveLength(1)
  })

  it('reads a reusable-workflow job, not only steps', () => {
    const text = ['jobs:', '  call:', '    uses: octo/repo/.github/workflows/x.yml@main'].join('\n')
    expect(findUnpinnedActions(text, 'ci.yml')).toEqual([
      'ci.yml:3  uses octo/repo/.github/workflows/x.yml@main — not pinned to a commit SHA with a # vX.Y.Z comment',
    ])
  })

  it('reports every offender, with CRLF line endings read the same as LF', () => {
    const text = workflow(
      'actions/checkout@v7',
      `actions/cache@${SHA} # v6.1.0`,
      'actions/setup-node@v7',
    ).replace(/\n/g, '\r\n')
    expect(findUnpinnedActions(text, 'smoke.yml').map((p) => p.split('  ')[0])).toEqual([
      'smoke.yml:4',
      'smoke.yml:6',
    ])
  })
})
