import { useCallback } from 'react'
import { useTranslation } from 'react-i18next'
import type { components } from '../api/schema'

/**
 * Where a stream or a receiver is in its life, as the backend reports it. One vocabulary for both directions:
 * the two enums share most of their members, and a word like *Listening* must read the same on either side.
 */
export type InstanceStatus =
  components['schemas']['StreamStatus'] | components['schemas']['ReceiverStatus']

/**
 * The catalogue key for each status.
 *
 * **This record is the gate**, as `failureText.ts`'s is: it is keyed by the generated unions, so a status added
 * to either backend enum fails `npm run typecheck` here instead of reaching the screen as untranslated English.
 * The annotation below makes `i18n:check` hold each key to the catalogue — a key carried as data is otherwise
 * only counted as reached, never checked to exist.
 */
// i18n-keys: status.instance.Idle status.instance.Scheduled status.instance.Listening
// i18n-keys: status.instance.Running status.instance.Paused status.instance.Stopped
// i18n-keys: status.instance.Complete status.instance.Error status.instance.Connected
const STATUS_KEYS: Record<InstanceStatus, string> = {
  Idle: 'status.instance.Idle',
  Scheduled: 'status.instance.Scheduled',
  Listening: 'status.instance.Listening',
  Running: 'status.instance.Running',
  Paused: 'status.instance.Paused',
  Stopped: 'status.instance.Stopped',
  Complete: 'status.instance.Complete',
  Error: 'status.instance.Error',
  Connected: 'status.instance.Connected',
}

/** A stream's or a receiver's status in the reader's language. */
export function useInstanceStatusText(): (status: InstanceStatus) => string {
  const { t } = useTranslation()
  return useCallback((status: InstanceStatus) => t(STATUS_KEYS[status]), [t])
}
