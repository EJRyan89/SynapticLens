import { describe, it, expect } from 'vitest'
import { findExecutionTimes } from '../../scripts/lib/execution-times.mjs'

const check = (name: string, text: string) => findExecutionTimes([{ name, text }])

describe('findExecutionTimes', () => {
  it('flags each shape of a recorded run in prose', () => {
    expect(check('d.md', 'the job has a measured mean of three minutes\n')).toHaveLength(1)
    expect(check('d.md', 'a passing diff finished in 4m01s end to end\n')).toHaveLength(1)
    expect(check('d.md', 'the whole run took 1h14m10s\n')).toHaveLength(1)
    expect(check('d.md', 'the scan took 12s on one run\n')).toHaveLength(1)
    expect(check('d.md', 'packaging is cheap (~52s)\n')).toHaveLength(1)
    expect(check('d.md', 'averaging 41s over 17 runs\n')).toHaveLength(1)
  })

  it('names the file, line and shape', () => {
    expect(check('d.md', 'intro\nit ran in 3.5s\n')).toEqual([
      'd.md:2: "ran in 3.5s" (a duration after a timing verb)',
    ])
  })

  it('passes a configured or specified duration', () => {
    expect(check('d.md', 'the bind times out after 30 seconds\n')).toEqual([])
    expect(check('d.md', 'batches flush every ~100ms\n')).toEqual([])
    expect(check('d.md', 'jitter below 5ms for gaps of 20ms or more\n')).toEqual([])
    expect(check('d.md', 'reconnect backoff 1→2→4→30s\n')).toEqual([])
  })

  it('passes durations inside code spans and fenced blocks', () => {
    expect(check('d.md', 'set `timeout-minutes: 30 # took 12s`\n')).toEqual([])
    expect(check('d.md', '```yaml\n# measured mean ~7m\n```\nplain\n')).toEqual([])
  })

  it('reads code through its comments only', () => {
    expect(
      check('ci.yml', 'timeout-minutes: 5 # deadlock guard; measured mean ~7s\n'),
    ).toHaveLength(2)
    expect(check('a.ts', 'const label = "took 12s" // a message\n')).toEqual([])
  })

  it('leaves the dated decision records alone', () => {
    expect(check('docs/adr/0003-levers.md', 'the run took 12s\n')).toEqual([])
  })
})
