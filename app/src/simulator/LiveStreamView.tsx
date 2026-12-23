import { useMemo, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Api } from '../api/http.js'
import { onMessagesSent } from '../api/signalr.js'
import FeedPane from '../shared/FeedPane.jsx'
import ValidationPanel from '../shared/ValidationPanel.jsx'
import { useLiveFeed } from '../shared/useLiveFeed.js'
import { SIM_FEED_BUFFER, SIM_FEED_COLUMNS } from '../settings/settingsPaths.js'
import { useSettings } from '../settings/settingsContext.js'
import type { components } from '../api/schema'
import { SENT_COLUMNS, type SentRow } from './liveStreamColumns.js'

/** One stream's sends: a `MessagesSent` hub event, or one entry of the read-back — the same shape. */
type SentBatch = components['schemas']['StreamFeed']
type Deliver = (streamId: string, rows: SentRow[]) => void

// A batch as rows of its stream, whichever way it came. A sent row is identified by where it sits in the replay
// (loop and index) and when it went, since one source message is sent again on every loop — and because a pushed
// row and the same row read back carry the same fields, they get the same key, which is how the feed drops one.
const deliverSent = (deliver: Deliver, p: SentBatch) =>
  deliver(
    p.streamId,
    p.items.map((it) => ({
      ...it,
      streamId: p.streamId,
      _key: `${p.streamId}-${it.loopNumber}-${it.messageIndex}-${it.sentAtUtc}`,
      _t: Date.parse(it.sentAtUtc),
    })),
  )

const subscribeSent = (workspaceId: string, deliver: Deliver) =>
  onMessagesSent<SentBatch>(workspaceId, (p) => deliverSent(deliver, p))

const readSent = async (workspaceId: string, deliver: Deliver) => {
  for (const batch of await Api.streamFeed(workspaceId)) deliverSent(deliver, batch)
}

// Rows are keyed by their own stream, so opening a message works identically in either view. Module-level, and so
// stable, because the open handler it keys is a prop of the memoized feed.
const fetchSent = (row: SentRow) => Api.streamMessage(row.streamId, row.messageIndex, row.controlId)

/**
 * Simulator's live view of SENT messages. Owns its own feed + detail state, scoped to the workspace, and
 * subscribes to `MessagesSent`. The feed wiring is the shared `useLiveFeed`; this is a dedicated component so
 * the sent-side view can diverge from the received-side one.
 *
 * Shows one stream at a time, or — with the header toggle — every stream in the workspace merged
 * chronologically, with a column naming each row's stream.
 */
export default function LiveStreamView({
  workspaceId,
  streamId,
  streams,
  noneYet,
}: {
  workspaceId: string
  streamId: string | null
  /** The workspace's streams, for the aggregate view's source column. */
  streams: { streamId: string; name: string }[]
  /**
   * What the pane says while there is no stream at all — what to do first, which the workspace knows and this
   * view does not. With none given, the usual prompt to select one.
   */
  noneYet?: ReactNode
}) {
  const { t } = useTranslation('feed')
  const { fieldPathNotation } = useSettings()
  // Memoized on the list, which gets a fresh identity on every refresh, so the labels change only when it does.
  const streamNames = useMemo(() => new Map(streams.map((s) => [s.streamId, s.name])), [streams])

  const { pane, openedRow } = useLiveFeed({
    workspaceId,
    selectedId: streamId,
    subscribe: subscribeSent,
    read: readSent,
    fetchMessage: fetchSent,
    registry: SENT_COLUMNS,
    columnsPath: SIM_FEED_COLUMNS,
    bufferPath: SIM_FEED_BUFFER,
    sourceKey: 'streamId',
    sourceLabels: streamNames,
    sourceColumnLabel: t('columns.stream'),
  })
  // The findings belong to the row, not to the message: the same message sent twice can be acknowledged
  // correctly once and wrongly the next time, so they are read off the opened row rather than re-derived from the
  // fetched detail — and only while its message is actually showing.
  const viewingFindings = pane.viewing ? (openedRow?.ackFindings ?? []) : []

  return (
    <div className="flex-1 min-w-0 flex flex-col h-full">
      <FeedPane
        {...pane}
        aggregateLabel={t('aggregate.streams')}
        feedLabel={t('gridLabel.sent')}
        detailExtra={
          // Only when there is something to say. A clean acknowledgement showing an empty findings table
          // would train the eye to skip the panel, which is the one place a real finding has to be seen.
          viewingFindings.length > 0 ? (
            <div className="shrink-0 border-t border-edge">
              <ValidationPanel results={viewingFindings} notation={fieldPathNotation} />
            </div>
          ) : null
        }
        emptyPrompt={noneYet ?? t('selectPrompt.stream')}
      />
    </div>
  )
}
