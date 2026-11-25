/**
 * The number a person reads for the message at a zero-based source position.
 *
 * Positions are zero-based everywhere a program reads them — the message endpoint, a finding's `messageIndex`, the
 * strip's test ids, the open-message state — and one-based only where a person does. This is the one place the two
 * meet, so the conversion happens at render and never in state: a displayed number handed back to the API opens
 * the message after the one that was clicked.
 */
export function messageNumber(index: number): number {
  return index + 1
}
