import type { components } from '../api/schema'

export type StreamStatus = components['schemas']['StreamStatus']

/** The action a stream card's primary button performs, or null when the stream is started and has nothing to do. */
export type PrimaryStreamAction = 'start' | 'pause' | 'resume' | null

/**
 * What the primary lifecycle button does for a stream in `status`.
 *
 * One button whose action follows the state, rather than Start, Pause and Resume side by side: three controls
 * that are all clickable whatever the stream is doing leave the operator to work out which one applies.
 * Listening has none — the stream is started and waiting for a peer to dial in, and there is no timeline yet to
 * pause — so the card shows Start disabled rather than a button that does nothing.
 */
export function primaryStreamAction(status: StreamStatus): PrimaryStreamAction {
  switch (status) {
    case 'Running':
      return 'pause'
    case 'Paused':
      return 'resume'
    case 'Listening':
      return null
    default:
      return 'start'
  }
}

/**
 * Whether Stop has anything to stop.
 *
 * Scheduled counts: a start that is still dialling reads as Scheduled until the connection is up, and Stop is how
 * a dial that hangs gets cancelled. A stream that never started stops as a harmless no-op, which is a better
 * failure than a Stop that is disabled at exactly the moment it is needed.
 */
export function canStopStream(status: StreamStatus): boolean {
  return (
    status === 'Scheduled' || status === 'Listening' || status === 'Running' || status === 'Paused'
  )
}
