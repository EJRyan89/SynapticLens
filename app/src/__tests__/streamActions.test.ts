import { describe, it, expect } from 'vitest'
import {
  canStopStream,
  primaryStreamAction,
  type StreamStatus,
} from '../simulator/streamActions.js'

/**
 * Which lifecycle controls a stream card offers, per status. The card shows one primary button whose action
 * follows the state plus Stop, so the table below is the whole of what an operator can press.
 */
describe('streamActions', () => {
  const table: [StreamStatus, ReturnType<typeof primaryStreamAction>, boolean][] = [
    ['Idle', 'start', false],
    // Scheduled is also what a start that is still dialling reads as, so Stop has to reach it.
    ['Scheduled', 'start', true],
    // Already started — bound, waiting for a peer — so nothing to start and nothing to pause yet.
    ['Listening', null, true],
    ['Running', 'pause', true],
    ['Paused', 'resume', true],
    ['Stopped', 'start', false],
    ['Complete', 'start', false],
    ['Error', 'start', false],
  ]

  it.each(table)('%s → primary %s, stop %s', (status, primary, stop) => {
    expect(primaryStreamAction(status)).toBe(primary)
    expect(canStopStream(status)).toBe(stop)
  })
})
