import { describe, it, expect } from 'vitest'
import {
  parseWorktrees,
  buildFleetRows,
  nestedTreeExcludes,
} from '../../scripts/lib/worktree-fleet.mjs'

// The fleet survey is what makes the orchestration hub aware of its worktrees, so its parsing is the part worth
// pinning: every field it shows comes from git porcelain output that nothing else in the repo reads.

const porcelain = [
  'worktree C:/Users/ERyan/GitHub/SynapticLens',
  'HEAD 196db3f0000000000000000000000000000000aa',
  'branch refs/heads/main',
  '',
  'worktree C:/Users/ERyan/GitHub/SynapticLens/.claude/worktrees/feat-x',
  'HEAD 0481f250000000000000000000000000000000bb',
  'branch refs/heads/feat/x',
  '',
].join('\n')

describe('parseWorktrees', () => {
  it('reads the path and short branch name of every worktree', () => {
    const trees = parseWorktrees(porcelain)

    expect(trees).toHaveLength(2)
    expect(trees[0]).toMatchObject({ path: 'C:/Users/ERyan/GitHub/SynapticLens', branch: 'main' })
    expect(trees[1]).toMatchObject({
      path: 'C:/Users/ERyan/GitHub/SynapticLens/.claude/worktrees/feat-x',
      branch: 'feat/x',
    })
  })

  it('reports a detached worktree rather than dropping it', () => {
    const trees = parseWorktrees(['worktree /tmp/wt', 'HEAD abc123', 'detached', ''].join('\n'))

    expect(trees).toHaveLength(1)
    expect(trees[0].branch).toBeNull()
  })
})

describe('buildFleetRows', () => {
  const rows = (over: Partial<Parameters<typeof buildFleetRows>[0]> = {}) =>
    buildFleetRows({
      worktrees: parseWorktrees(porcelain),
      statusByPath: {},
      divergenceByPath: {},
      ...over,
    })

  it('marks the first worktree as the hub, whatever it is called', () => {
    const [hub, tree] = rows()

    expect(hub.isHub).toBe(true)
    expect(tree.isHub).toBe(false)
  })

  it('counts dirty files from porcelain status output', () => {
    const [, tree] = rows({
      statusByPath: {
        'C:/Users/ERyan/GitHub/SynapticLens/.claude/worktrees/feat-x':
          ' M app/src/App.tsx\n?? app/src/new.ts\n',
      },
    })

    expect(tree.dirty).toBe(2)
  })

  it('counts a clean tree as zero dirty rather than one blank line', () => {
    const [, tree] = rows({
      statusByPath: { 'C:/Users/ERyan/GitHub/SynapticLens/.claude/worktrees/feat-x': '' },
    })

    expect(tree.dirty).toBe(0)
  })

  it('reads behind then ahead from the left-right count', () => {
    const [, tree] = rows({
      divergenceByPath: { 'C:/Users/ERyan/GitHub/SynapticLens/.claude/worktrees/feat-x': '3\t2' },
    })

    expect(tree.behind).toBe(3)
    expect(tree.ahead).toBe(2)
  })

  it('flags a tree that has fallen behind main as needing a rebase', () => {
    const [, tree] = rows({
      divergenceByPath: { 'C:/Users/ERyan/GitHub/SynapticLens/.claude/worktrees/feat-x': '1\t1' },
    })

    expect(tree.needsRebase).toBe(true)
  })

  it('calls a tree ready to merge only when it has commits and a clean tree', () => {
    const ready = rows({
      divergenceByPath: { 'C:/Users/ERyan/GitHub/SynapticLens/.claude/worktrees/feat-x': '0\t2' },
    })[1]
    const working = rows({
      divergenceByPath: { 'C:/Users/ERyan/GitHub/SynapticLens/.claude/worktrees/feat-x': '0\t2' },
      statusByPath: { 'C:/Users/ERyan/GitHub/SynapticLens/.claude/worktrees/feat-x': ' M a.ts' },
    })[1]

    expect(ready.state).toBe('ready to merge')
    expect(working.state).toBe('in progress')
  })

  it('describes a branch with no commits yet as empty, not ready', () => {
    expect(rows()[1].state).toBe('no commits')
  })

  it('never describes the hub as ready to merge or in progress', () => {
    expect(
      rows({ statusByPath: { 'C:/Users/ERyan/GitHub/SynapticLens': ' M a.ts' } })[0].state,
    ).toBe('hub')
  })
})

// Task worktrees live inside the hub, so a plain `git status` in the hub would count each one as an untracked
// entry whenever the hub's .gitignore does not hide them — and the hub would read as dirty because others work.
describe('nestedTreeExcludes', () => {
  const trees = parseWorktrees(porcelain)

  it('leaves every nested worktree out of the hub’s status', () => {
    expect(nestedTreeExcludes(trees[0], trees, 'win32')).toEqual([
      ':(exclude).claude/worktrees/feat-x',
    ])
  })

  it('leaves nothing out of a worktree that holds no other', () => {
    expect(nestedTreeExcludes(trees[1], trees, 'win32')).toEqual([])
  })

  it('compares Windows paths without regard to case or separator', () => {
    const mixed = [
      { path: 'C:\\Users\\ERyan\\GitHub\\SynapticLens\\', branch: 'main' },
      { path: 'c:/users/eryan/github/SynapticLens/.claude/worktrees/fix-y', branch: 'fix/y' },
    ]
    expect(nestedTreeExcludes(mixed[0], mixed, 'win32')).toEqual([
      ':(exclude).claude/worktrees/fix-y',
    ])
    expect(nestedTreeExcludes(mixed[0], mixed, 'linux')).toEqual([])
  })

  it('does not mistake a sibling whose name starts with the hub’s for a nested tree', () => {
    const siblings = [
      { path: '/work/SynapticLens', branch: 'main' },
      { path: '/work/SynapticLens-trees/feat-x', branch: 'feat/x' },
    ]
    expect(nestedTreeExcludes(siblings[0], siblings, 'linux')).toEqual([])
  })
})
