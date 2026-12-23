import { useMemo, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Api } from '../api/http.js'
import { onMessagesReceived } from '../api/signalr.js'
import FeedPane from '../shared/FeedPane.jsx'
import { receiverLabel } from '../shared/transportLabels.js'
import { useLiveFeed } from '../shared/useLiveFeed.js'
import { RECV_FEED_BUFFER, RECV_FEED_COLUMNS } from '../settings/settingsPaths.js'
import type { components } from '../api/schema'
import { RECEIVED_COLUMNS, type ReceivedRow } from './receivedStreamColumns.js'

/** One receiver's messages: a `MessagesReceived` hub event, or one entry of the read-back — the same shape. */
type ReceivedBatch = components['schemas']['ReceiverFeed']
type Deliver = (receiverId: string, rows: ReceivedRow[]) => void

// A batch as rows of its receiver, whichever way it came. A received row is identified by its place in the
// receiver's capture, which is also what reading its message back asks for — and which a pushed row and the same
// row read back share, so the feed keeps one.
const deliverReceived = (deliver: Deliver, p: ReceivedBatch) =>
  deliver(
    p.receiverId,
    p.items.map((it) => ({
      ...it,
      receiverId: p.receiverId,
      _key: `${p.receiverId}-${it.index}`,
      _t: Date.parse(it.receivedAtUtc),
    })),
  )

const subscribeReceived = (workspaceId: string, deliver: Deliver) =>
  onMessagesReceived<ReceivedBatch>(workspaceId, (p) => deliverReceived(deliver, p))

const readReceived = async (workspaceId: string, deliver: Deliver) => {
  for (const batch of await Api.receiverFeed(workspaceId)) deliverReceived(deliver, batch)
}

// Rows are keyed by their own receiver, so opening a message works identically in either view. Module-level, and
// so stable, because the open handler it keys is a prop of the memoized feed.
const fetchReceived = (row: ReceivedRow) => Api.receiverMessage(row.receiverId, row.index)

/**
 * Receiver's live view of RECEIVED messages. Owns its own feed + detail state, scoped to the workspace, and
 * subscribes to `MessagesReceived`. The feed wiring is the shared `useLiveFeed`; this is a dedicated component
 * so the received-side view can diverge from the sent-side one.
 *
 * Shows one connection at a time, or — with the header toggle — every connection in the workspace merged
 * chronologically, with a column naming each row's connection.
 */
export default function ReceivedStreamView({
  workspaceId,
  receiverId,
  receivers,
  noneYet,
}: {
  workspaceId: string
  receiverId: string | null
  /** The workspace's receivers, for the aggregate view's source column. */
  receivers: { receiverId: string; protocol: string; role: string; port: number }[]
  /**
   * What the pane says while there is no receiver at all — what to do first, which the workspace knows and this
   * view does not. With none given, the usual prompt to select one.
   */
  noneYet?: ReactNode
}) {
  const { t } = useTranslation('feed')
  // Receivers have no user-given name, so a connection is labelled the way the receiver list labels it. Memoized
  // on the list, which gets a fresh identity on every refresh, so the labels change only when it does.
  const receiverLabels = useMemo(
    () => new Map(receivers.map((r) => [r.receiverId, receiverLabel(r)])),
    [receivers],
  )

  const { pane } = useLiveFeed({
    workspaceId,
    selectedId: receiverId,
    subscribe: subscribeReceived,
    read: readReceived,
    fetchMessage: fetchReceived,
    registry: RECEIVED_COLUMNS,
    columnsPath: RECV_FEED_COLUMNS,
    bufferPath: RECV_FEED_BUFFER,
    sourceKey: 'receiverId',
    sourceLabels: receiverLabels,
    sourceColumnLabel: t('columns.connection'),
  })

  return (
    <div className="flex-1 min-w-0 flex flex-col h-full">
      <FeedPane
        {...pane}
        aggregateLabel={t('aggregate.connections')}
        feedLabel={t('gridLabel.received')}
        emptyPrompt={noneYet ?? t('selectPrompt.receiver')}
      />
    </div>
  )
}
