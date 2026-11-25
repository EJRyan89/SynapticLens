import { useCallback, useState } from 'react'
import { useTranslation } from 'react-i18next'
import type { components } from '../api/schema'
import { useFailureText } from './failureText.js'

type MessageDetail = components['schemas']['MessageDetail']

/**
 * The message a live feed has open, and why one would not open.
 *
 * Shared by both directions because opening a row is the same act on either side — fetch it, show it, say why
 * not — and the parity rule is that what is not direction-specific is written once. The fetch is the caller's,
 * since which endpoint a row reads from is direction-specific.
 *
 * **A failure takes the viewer's place**, so a row that will not open never looks like a click that did nothing.
 * The commonest cause is a message the capture has already let go of to stay within its limit, which the API
 * names, so the sentence is the catalogue's (`useFailureText`).
 *
 * @param fetch Reads the row's message. **Must be stable** — it keys the open handler, which the memoized feed
 * receives as a prop.
 */
export function useFeedMessage<Row extends { _key: string }>(
  fetch: (row: Row) => Promise<MessageDetail>,
) {
  const { t } = useTranslation('feed')
  const failureText = useFailureText()
  const [viewing, setViewing] = useState<MessageDetail | null>(null)
  // The row last asked for, opened or not: it carries the selection, and anything the caller shows beside the
  // message (the Simulator's acknowledgement findings) is read from it.
  const [openedRow, setOpenedRow] = useState<Row | null>(null)
  const [openError, setOpenError] = useState<string | null>(null)

  const open = useCallback(
    async (row: Row) => {
      try {
        const message = await fetch(row)
        setViewing(message)
        setOpenError(null)
      } catch (e: unknown) {
        setViewing(null)
        setOpenError(failureText(e, t('openFailed.noReason')))
      }
      setOpenedRow(row)
    },
    [fetch, failureText, t],
  )

  const close = useCallback(() => {
    setViewing(null)
    setOpenedRow(null)
    setOpenError(null)
  }, [])

  return { viewing, openedRow, selectedKey: openedRow?._key ?? null, openError, open, close }
}
