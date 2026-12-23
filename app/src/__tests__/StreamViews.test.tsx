import { render, screen, act, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach } from 'vitest'

// Capture the handlers each view registers so we can drive events and prove isolation.
const handlers: { sent?: (p: unknown) => void; received?: (p: unknown) => void } = {}
// And the connection's "connected" signal, so a test can say the hub came up after an instance produced something.
const connectedListeners = new Set<() => void>()
vi.mock('../api/signalr.js', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/signalr.js')>()), // keep real trackSubscriptions
  onConnected: (listener: () => void) => {
    connectedListeners.add(listener)
    return () => connectedListeners.delete(listener)
  },
  onMessagesSent: vi.fn((_ws, h) => {
    handlers.sent = h
    return Promise.resolve(() => {})
  }),
  onMessagesReceived: vi.fn((_ws, h) => {
    handlers.received = h
    return Promise.resolve(() => {})
  }),
}))
vi.mock('../api/http.js', () => ({
  Api: {
    streamMessage: vi.fn(),
    receiverMessage: vi.fn(),
    streamFeed: vi.fn(() => Promise.resolve([])),
    receiverFeed: vi.fn(() => Promise.resolve([])),
  },
}))

import { Api } from '../api/http.js'
import LiveStreamView from '../simulator/LiveStreamView.jsx'
import ReceivedStreamView from '../receiver/ReceivedStreamView.jsx'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'
import { SENT_COLUMNS } from '../simulator/liveStreamColumns.js'
import type { ReactNode } from 'react'

// The views read the field-path-notation preference from settings, so render them inside the provider.
const renderView = (node: ReactNode) => render(<SettingsProvider>{node}</SettingsProvider>)

// Rendered feed rows in document order, as `cell | cell | …` strings. Order matters for the aggregate
// tests — asserting presence alone would pass on an unsorted merge.
const feedRows = () =>
  Array.from(document.querySelectorAll('tbody tr')).map((tr) =>
    Array.from(tr.querySelectorAll('td'))
      .map((td) => td.textContent)
      .join(' | '),
  )

const sent = (streamId: string, sentAtUtc: string, msgType: string, messageIndex = 0) => ({
  workspaceId: 'w1',
  streamId,
  items: [
    {
      messageIndex,
      loopNumber: 0,
      sentAtUtc,
      byteLength: 1,
      msgType,
      ack: 'AA' as const,
      ackFindings: [],
      controlId: 'MSGA1B2',
      patientId: 'PAT1234567',
      sender: 'SendApp|SendFac',
      receiver: 'RecvApp|RecvFac',
      messageTime: '2024-01-02T03:04:05Z',
    },
  ],
})

beforeEach(() => {
  handlers.sent = undefined
  handlers.received = undefined
  connectedListeners.clear()
  localStorage.clear()
  vi.clearAllMocks()
  vi.mocked(Api.streamFeed).mockResolvedValue([])
  vi.mocked(Api.receiverFeed).mockResolvedValue([])
})

// A pushed batch as the read-back answers it: the same thing, without the workspace the hub event carries.
const asReadBack = ({ streamId, items }: ReturnType<typeof sent>) => ({ streamId, items })

const connect = () =>
  act(async () => {
    for (const listener of connectedListeners) listener()
  })

// The order the live-feed bug needed: the instance produces messages, and only then does the hub connect. Nothing
// was pushed to this view, so the rows can reach it only by being read back — in both directions of the pair.
describe('a feed whose connection came up after its instance produced messages', () => {
  it('LiveStreamView shows what the stream sent before the hub connected', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-abc" streams={[]} />)
    await act(async () => {})
    expect(screen.queryByText('ADT^A01')).not.toBeInTheDocument()

    vi.mocked(Api.streamFeed).mockResolvedValue([
      asReadBack(sent('stream-abc', '2026-01-01T00:00:00Z', 'ADT^A01')),
    ])
    await connect()

    expect(Api.streamFeed).toHaveBeenCalledWith('w1')
    expect(screen.getByText('ADT^A01')).toBeInTheDocument()
  })

  it('ReceivedStreamView shows what the receiver took in before the hub connected', async () => {
    renderView(<ReceivedStreamView workspaceId="w1" receiverId="recv-xyz" receivers={[]} />)
    await act(async () => {})
    expect(screen.queryByText('ORU^R01')).not.toBeInTheDocument()

    vi.mocked(Api.receiverFeed).mockResolvedValue([
      {
        receiverId: 'recv-xyz',
        items: [
          {
            index: 0,
            msgType: 'ORU^R01',
            sender: 'DeviceA',
            receivedAtUtc: '2026-01-01T00:00:00Z',
            byteLength: 99,
            ack: 'AA',
            controlId: 'C1',
            messageTime: null,
            receiver: 'R|RF',
            patientId: '',
          },
        ],
      },
    ])
    await connect()

    expect(Api.receiverFeed).toHaveBeenCalledWith('w1')
    expect(screen.getByText('ORU^R01')).toBeInTheDocument()
  })

  it('shows a row that was both pushed and read back once', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-abc" streams={[]} />)
    await act(async () => {})
    const pushed = sent('stream-abc', '2026-01-01T00:00:00Z', 'ADT^A01')
    await act(async () => handlers.sent!(pushed))

    vi.mocked(Api.streamFeed).mockResolvedValue([asReadBack(pushed)])
    await connect()

    expect(screen.getAllByText('ADT^A01')).toHaveLength(1)
  })
})

describe('dedicated stream views', () => {
  it('LiveStreamView renders sent messages and only subscribes to MessagesSent', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-abc" streams={[]} />)
    await act(async () => {}) // let the subscription effect run

    await act(async () => {
      handlers.sent!({
        workspaceId: 'w1',
        streamId: 'stream-abc',
        items: [
          {
            messageIndex: 0,
            loopNumber: 0,
            sentAtUtc: '2026-01-01T00:00:00Z',
            byteLength: 42,
            msgType: 'ADT^A01',
            ack: 'AA',
            ackFindings: [],
          },
        ],
      })
    })

    expect(screen.getByText('ADT^A01')).toBeInTheDocument()
    expect(handlers.received).toBeUndefined() // doesn't touch the received feed
  })

  it('ReceivedStreamView renders received messages and only subscribes to MessagesReceived', async () => {
    renderView(<ReceivedStreamView workspaceId="w1" receiverId="recv-xyz" receivers={[]} />)
    await act(async () => {})

    await act(async () => {
      handlers.received!({
        workspaceId: 'w1',
        receiverId: 'recv-xyz',
        items: [
          {
            index: 0,
            receivedAtUtc: '2026-01-01T00:00:00Z',
            sender: 'DeviceA',
            msgType: 'ORU^R01',
            byteLength: 99,
            ack: 'AA',
          },
        ],
      })
    })

    expect(screen.getByText('ORU^R01')).toBeInTheDocument()
    expect(screen.getByText('DeviceA')).toBeInTheDocument()
    expect(handlers.sent).toBeUndefined() // doesn't touch the sent feed
  })

  it('opens the detailed message viewer when a row is clicked, and closes it', async () => {
    vi.mocked(Api.streamMessage).mockResolvedValue({
      msgType: 'ADT^A01',
      raw: 'MSH|^~\\&|SENDER',
    } as unknown as Awaited<ReturnType<typeof Api.streamMessage>>)

    renderView(<LiveStreamView workspaceId="w1" streamId="stream-abc" streams={[]} />)
    await act(async () => {})
    await act(async () => {
      handlers.sent!({
        workspaceId: 'w1',
        streamId: 'stream-abc',
        items: [
          {
            messageIndex: 0,
            loopNumber: 0,
            sentAtUtc: '2026-01-01T00:00:00Z',
            byteLength: 42,
            msgType: 'ADT^A01',
            ack: 'AA',
            ackFindings: [],
            controlId: '7K2QXA-1',
          },
        ],
      })
    })

    // Click the feed row → fetch + reveal the viewer. Its segment header 'MSH' is unique to the viewer
    // (the feed row shows the msgType 'ADT^A01', not the raw segments).
    await act(async () => {
      fireEvent.click(screen.getByText('ADT^A01'))
    })
    expect(await screen.findByText('MSH')).toBeInTheDocument()
    // With the row's control id, so a stream issuing fresh ones shows the id this send carried, not the source's.
    expect(Api.streamMessage).toHaveBeenCalledWith('stream-abc', 0, '7K2QXA-1')

    fireEvent.click(screen.getByRole('button', { name: 'Close message viewer' }))
    expect(screen.queryByText('MSH')).not.toBeInTheDocument()
  })

  // A row that will not open must not look like a click that did nothing. The commonest cause is a message the
  // capture has already let go of to stay within its limit, which the API names — so the sentence says that.
  describe('a message that cannot be opened', () => {
    const noLongerHeld = {
      isAxiosError: true,
      response: {
        data: {
          kind: 'MessageNoLongerHeld',
          detail: 'Message 0 is no longer held; the capture keeps the most recent 1000.',
        },
      },
    }

    it('says why in place of the viewer, on the sent feed', async () => {
      vi.mocked(Api.streamMessage).mockRejectedValue(noLongerHeld)
      renderView(<LiveStreamView workspaceId="w1" streamId="s1" streams={[]} />)
      await act(async () => {})
      await act(async () => handlers.sent!(sent('s1', '2026-01-01T00:00:00Z', 'ADT^A01')))

      await act(async () => {
        fireEvent.click(screen.getByText('ADT^A01'))
      })

      expect(await screen.findByRole('alert')).toHaveTextContent('is no longer held')
    })

    it('says why in place of the viewer, on the received feed — the parity half', async () => {
      vi.mocked(Api.receiverMessage).mockRejectedValue(noLongerHeld)
      renderView(<ReceivedStreamView workspaceId="w1" receiverId="r1" receivers={[]} />)
      await act(async () => {})
      await act(async () =>
        handlers.received!({
          workspaceId: 'w1',
          receiverId: 'r1',
          items: [
            { index: 0, receivedAtUtc: '2026-01-01T00:00:00Z', msgType: 'ORU^R01', ack: 'AA' },
          ],
        }),
      )

      await act(async () => {
        fireEvent.click(screen.getByText('ORU^R01'))
      })

      expect(await screen.findByRole('alert')).toHaveTextContent('is no longer held')
    })

    it('clears the failure once another row opens, and when it is dismissed', async () => {
      vi.mocked(Api.streamMessage)
        .mockRejectedValueOnce(noLongerHeld)
        .mockResolvedValue({ msgType: 'ADT^A01', raw: 'MSH|^~\\&|SENDER' } as unknown as Awaited<
          ReturnType<typeof Api.streamMessage>
        >)
      renderView(<LiveStreamView workspaceId="w1" streamId="s1" streams={[]} />)
      await act(async () => {})
      await act(async () => handlers.sent!(sent('s1', '2026-01-01T00:00:00Z', 'ADT^A01')))

      await act(async () => {
        fireEvent.click(screen.getByText('ADT^A01'))
      })
      expect(await screen.findByRole('alert')).toBeInTheDocument()
      fireEvent.click(screen.getByRole('button', { name: 'Dismiss' }))
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()

      await act(async () => {
        fireEvent.click(screen.getByText('ADT^A01'))
      })
      expect(await screen.findByText('MSH')).toBeInTheDocument()
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    })
  })

  it('shows only the selected stream, filtering out other streams', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await act(async () => {
      handlers.sent!({
        workspaceId: 'w1',
        streamId: 'stream-A',
        items: [
          {
            messageIndex: 0,
            loopNumber: 0,
            sentAtUtc: '2026-01-01T00:00:00Z',
            byteLength: 1,
            msgType: 'ADT^A01',
            ack: 'AA',
            ackFindings: [],
          },
        ],
      })
      handlers.sent!({
        workspaceId: 'w1',
        streamId: 'stream-B',
        items: [
          {
            messageIndex: 0,
            loopNumber: 0,
            sentAtUtc: '2026-01-01T00:00:01Z',
            byteLength: 1,
            msgType: 'ORU^R01',
            ack: 'AA',
            ackFindings: [],
          },
        ],
      })
    })

    expect(screen.getByText('ADT^A01')).toBeInTheDocument() // selected stream
    expect(screen.queryByText('ORU^R01')).not.toBeInTheDocument() // other stream filtered out
  })

  it('aggregates every stream when the toggle is on, and re-filters when it is off', async () => {
    renderView(
      <LiveStreamView
        workspaceId="w1"
        streamId="stream-A"
        streams={[
          { streamId: 'stream-A', name: 'Alpha' },
          { streamId: 'stream-B', name: 'Bravo' },
        ]}
      />,
    )
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01'))
      handlers.sent!(sent('stream-B', '2026-01-01T00:00:01Z', 'ORU^R01'))
    })

    expect(screen.queryByText('ORU^R01')).not.toBeInTheDocument() // single mode: filtered

    fireEvent.click(screen.getByLabelText('All streams'))
    expect(screen.getByText('ADT^A01')).toBeInTheDocument()
    expect(screen.getByText('ORU^R01')).toBeInTheDocument()

    fireEvent.click(screen.getByLabelText('All streams'))
    expect(screen.queryByText('ORU^R01')).not.toBeInTheDocument() // back to the selected stream only
  })

  it('orders aggregated rows by message time, not by the order batches arrived', async () => {
    renderView(
      <LiveStreamView
        workspaceId="w1"
        streamId="stream-A"
        streams={[
          { streamId: 'stream-A', name: 'Alpha' },
          { streamId: 'stream-B', name: 'Bravo' },
        ]}
      />,
    )
    await act(async () => {})
    await act(async () => {
      // Stream A's message is *later* but arrives first — a merge that just concatenates the buckets
      // would render it first.
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:02Z', 'ADT^A01'))
      handlers.sent!(sent('stream-B', '2026-01-01T00:00:01Z', 'ORU^R01'))
    })
    fireEvent.click(screen.getByLabelText('All streams'))

    const rows = feedRows()
    expect(rows[0]).toContain('ORU^R01') // 00:00:01
    expect(rows[1]).toContain('ADT^A01') // 00:00:02
  })

  it('orders fractional-second timestamps correctly (numeric compare, not string)', async () => {
    // '…:00.5Z' sorts BEFORE '…:00Z' lexicographically, because '.' < 'Z'. Only a numeric compare of the
    // parsed instants puts the half-second-later message second.
    renderView(
      <LiveStreamView
        workspaceId="w1"
        streamId="stream-A"
        streams={[
          { streamId: 'stream-A', name: 'Alpha' },
          { streamId: 'stream-B', name: 'Bravo' },
        ]}
      />,
    )
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01'))
      handlers.sent!(sent('stream-B', '2026-01-01T00:00:00.5Z', 'ORU^R01'))
    })
    fireEvent.click(screen.getByLabelText('All streams'))

    const rows = feedRows()
    expect(rows[0]).toContain('ADT^A01') // 00:00:00.0
    expect(rows[1]).toContain('ORU^R01') // 00:00:00.5
  })

  it('adds a source column naming the stream only while aggregated', async () => {
    renderView(
      <LiveStreamView
        workspaceId="w1"
        streamId="stream-A"
        streams={[
          { streamId: 'stream-A', name: 'Alpha' },
          { streamId: 'stream-B', name: 'Bravo' },
        ]}
      />,
    )
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01'))
      handlers.sent!(sent('stream-B', '2026-01-01T00:00:01Z', 'ORU^R01'))
    })

    expect(screen.queryByRole('columnheader', { name: 'Stream' })).not.toBeInTheDocument()

    fireEvent.click(screen.getByLabelText('All streams'))
    expect(screen.getByRole('columnheader', { name: 'Stream' })).toBeInTheDocument()
    // The name the user gave the stream, not its opaque id.
    expect(screen.getByText('Alpha')).toBeInTheDocument()
    expect(screen.getByText('Bravo')).toBeInTheDocument()
  })

  it('still renders rows whose stream has since been deleted, labelled with its id', async () => {
    // Buffered rows outlive the stream that produced them, so the label lookup must not drop the row.
    renderView(
      <LiveStreamView
        workspaceId="w1"
        streamId="stream-A"
        streams={[{ streamId: 'stream-A', name: 'Alpha' }]}
      />,
    )
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01'))
      handlers.sent!(sent('stream-gone', '2026-01-01T00:00:01Z', 'ORU^R01'))
    })
    fireEvent.click(screen.getByLabelText('All streams'))

    expect(screen.getByText('ORU^R01')).toBeInTheDocument()
    expect(screen.getByText('stream-gone')).toBeInTheDocument()
  })

  it('counts every buffered message across streams while aggregated', async () => {
    renderView(
      <LiveStreamView
        workspaceId="w1"
        streamId="stream-A"
        streams={[
          { streamId: 'stream-A', name: 'Alpha' },
          { streamId: 'stream-B', name: 'Bravo' },
        ]}
      />,
    )
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01', 0))
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:01Z', 'ADT^A01', 1))
      handlers.sent!(sent('stream-B', '2026-01-01T00:00:02Z', 'ORU^R01', 0))
    })

    expect(screen.getByText('2 messages')).toBeInTheDocument() // stream-A only
    fireEvent.click(screen.getByLabelText('All streams'))
    expect(screen.getByText('3 messages')).toBeInTheDocument() // both streams
  })

  it('aggregates receivers too, labelling each row with its connection', async () => {
    // Parity: the received side gets the same capability. Receivers have no user-given name, so the label
    // is the same protocol/role/port string the left-hand receiver list shows.
    renderView(
      <ReceivedStreamView
        workspaceId="w1"
        receiverId="recv-1"
        receivers={[
          { receiverId: 'recv-1', protocol: 'Tcp', role: 'Server', port: 8000 },
          { receiverId: 'recv-2', protocol: 'Udp', role: 'Server', port: 9000 },
        ]}
      />,
    )
    await act(async () => {})
    await act(async () => {
      handlers.received!({
        workspaceId: 'w1',
        receiverId: 'recv-1',
        items: [
          {
            index: 0,
            receivedAtUtc: '2026-01-01T00:00:00Z',
            sender: 'DeviceA',
            msgType: 'ORU^R01',
            byteLength: 1,
            ack: 'AA',
          },
        ],
      })
      handlers.received!({
        workspaceId: 'w1',
        receiverId: 'recv-2',
        items: [
          {
            index: 0,
            receivedAtUtc: '2026-01-01T00:00:01Z',
            sender: 'DeviceB',
            msgType: 'ADT^A01',
            byteLength: 1,
            ack: 'NoAck',
          },
        ],
      })
    })

    expect(screen.queryByText('DeviceB')).not.toBeInTheDocument()

    fireEvent.click(screen.getByLabelText('All connections'))
    expect(screen.getByText('DeviceA')).toBeInTheDocument()
    expect(screen.getByText('DeviceB')).toBeInTheDocument()
    expect(screen.getByText('TCP/Server :8000')).toBeInTheDocument()
    expect(screen.getByText('UDP/Server :9000')).toBeInTheDocument()
  })

  it('shows a prompt (no feed) when no stream is selected', () => {
    renderView(<LiveStreamView workspaceId="w1" streamId={null} streams={[]} />)
    expect(screen.getByText('Select a stream to view its messages')).toBeInTheDocument()
  })

  it('keeps the message counter live across successive batches (memoized feed still updates)', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})

    const push = (i: number) =>
      handlers.sent!({
        workspaceId: 'w1',
        streamId: 'stream-A',
        items: [
          {
            messageIndex: i,
            loopNumber: 0,
            sentAtUtc: `2026-01-01T00:00:0${i}Z`,
            byteLength: 1,
            msgType: 'ADT^A01',
            ack: 'AA',
            ackFindings: [],
          },
        ],
      })

    await act(async () => push(0))
    expect(screen.getByText('1 message')).toBeInTheDocument()
    await act(async () => push(1))
    expect(screen.getByText('2 messages')).toBeInTheDocument()
    await act(async () => push(2))
    expect(screen.getByText('3 messages')).toBeInTheDocument()
  })
})

// Seed a column config into the settings blob SettingsProvider hydrates from, before rendering.
const seedColumns = (domain: 'simulator' | 'receiver', ids: string[]) =>
  localStorage.setItem(
    'synapticlens.settings',
    JSON.stringify({ version: 1, hl7: { [domain]: { feedColumns: ids } } }),
  )

// Header text (column labels) of the currently-rendered feed table, in order.
const headers = () => Array.from(document.querySelectorAll('thead th')).map((th) => th.textContent)

describe('configurable feed columns', () => {
  const pushSent = async () =>
    act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01'))
    })

  it('renders only the configured columns, in the configured order', async () => {
    seedColumns('simulator', ['type', 'time']) // reordered, and bytes/ack hidden
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await pushSent()

    expect(headers()).toEqual(['Type', 'Sent'])
    expect(screen.queryByRole('columnheader', { name: 'Bytes' })).not.toBeInTheDocument()
    expect(screen.queryByRole('columnheader', { name: 'ACK' })).not.toBeInTheDocument()
  })

  it('ignores an id the registry no longer knows', async () => {
    seedColumns('simulator', ['type', 'nonsense'])
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await pushSent()
    expect(headers()).toEqual(['Type']) // unknown dropped, known kept
  })

  it('falls back to the default columns when the config resolves to nothing (never column-less)', async () => {
    seedColumns('simulator', ['nope'])
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    // The *default-visible* set, not the whole registry: a config that no longer resolves should land where a
    // fresh install does, rather than surfacing 'Message time', which opts out of being shown by default.
    expect(headers()).toEqual(['Sent', 'Sender', 'Control ID', 'Type', 'Bytes', 'ACK'])
  })

  it('still prepends the aggregate source column regardless of the configured set', async () => {
    seedColumns('simulator', ['type']) // even with a single configured column
    renderView(
      <LiveStreamView
        workspaceId="w1"
        streamId="stream-A"
        streams={[{ streamId: 'stream-A', name: 'Alpha' }]}
      />,
    )
    await act(async () => {})
    await pushSent()

    fireEvent.click(screen.getByLabelText('All streams'))
    expect(headers()).toEqual(['Stream', 'Type']) // source column first, then the one configured column
  })

  it('applies the receiver config independently (its own key)', async () => {
    seedColumns('receiver', ['sender', 'ack']) // receiver-only shape, no time/type/bytes
    renderView(<ReceivedStreamView workspaceId="w1" receiverId="recv-1" receivers={[]} />)
    await act(async () => {})
    await act(async () => {
      handlers.received!({
        workspaceId: 'w1',
        receiverId: 'recv-1',
        items: [
          {
            index: 0,
            receivedAtUtc: '2026-01-01T00:00:00Z',
            sender: 'DeviceA',
            msgType: 'ORU^R01',
            byteLength: 1,
            ack: 'AA',
          },
        ],
      })
    })

    expect(headers()).toEqual(['Sender', 'ACK'])
    expect(screen.getByText('DeviceA')).toBeInTheDocument()
    expect(screen.queryByText('ORU^R01')).not.toBeInTheDocument() // type column hidden
  })
})

// Seed a buffer policy into the settings blob before rendering.
const seedBuffer = (domain: 'simulator' | 'receiver', policy: Record<string, unknown>) =>
  localStorage.setItem(
    'synapticlens.settings',
    JSON.stringify({ version: 1, hl7: { [domain]: { feedBuffer: policy } } }),
  )

const dataRowCount = () => document.querySelectorAll('tbody tr').length

describe('feed buffer bounding', () => {
  it('holds only the last N messages and the header counts held, not total seen (simulator)', async () => {
    seedBuffer('simulator', { mode: 'messages', messages: 2, minutes: 10, megabytes: 5 })
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})

    for (let i = 0; i < 5; i++) {
      await act(async () => {
        handlers.sent!(sent('stream-A', `2026-01-01T00:00:0${i}Z`, `T${i}`, i))
      })
    }

    // Five sent, but the buffer holds two — and the header reflects the held count, not the five seen.
    expect(dataRowCount()).toBe(2)
    expect(screen.getByText('2 messages')).toBeInTheDocument()
    expect(screen.getByText('T4')).toBeInTheDocument() // newest kept
    expect(screen.queryByText('T0')).not.toBeInTheDocument() // oldest dropped
  })

  it('holds only the last N messages (receiver — parity)', async () => {
    seedBuffer('receiver', { mode: 'messages', messages: 2, minutes: 10, megabytes: 5 })
    renderView(<ReceivedStreamView workspaceId="w1" receiverId="recv-1" receivers={[]} />)
    await act(async () => {})

    for (let i = 0; i < 4; i++) {
      await act(async () => {
        handlers.received!({
          workspaceId: 'w1',
          receiverId: 'recv-1',
          items: [
            {
              index: i,
              receivedAtUtc: `2026-01-01T00:00:0${i}Z`,
              sender: `Dev${i}`,
              msgType: 'ORU^R01',
              byteLength: 10,
              ack: 'AA',
            },
          ],
        })
      })
    }

    expect(dataRowCount()).toBe(2)
    expect(screen.getByText('2 messages')).toBeInTheDocument()
    expect(screen.getByText('Dev3')).toBeInTheDocument()
    expect(screen.queryByText('Dev0')).not.toBeInTheDocument()
  })

  it('defaults to holding everything within the render cap (unlimited-seeming for short runs)', async () => {
    // No seeded policy → the default (messages, 1000). A handful of messages are all retained.
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    for (let i = 0; i < 3; i++) {
      await act(async () => {
        handlers.sent!(sent('stream-A', `2026-01-01T00:00:0${i}Z`, `T${i}`, i))
      })
    }
    expect(dataRowCount()).toBe(3)
    expect(screen.getByText('3 messages')).toBeInTheDocument()
  })
})

describe('acknowledgement findings', () => {
  // Established here, not per test: `vi.clearAllMocks()` in the outer `beforeEach` clears *calls* but leaves
  // implementations in place, so a per-test `mockResolvedValue` leaks forward into whatever runs next.
  beforeEach(() => {
    vi.mocked(Api.streamMessage).mockReset()
    vi.mocked(Api.streamMessage).mockResolvedValue({
      index: 0,
      msgType: 'ADT^A01',
      raw: 'MSH|^~',
      startTime: '2026-01-01T00:00:00Z',
      byteLength: 1,
    } as Awaited<ReturnType<typeof Api.streamMessage>>)
  })

  const withFindings = (findings: unknown[]) => ({
    workspaceId: 'w1',
    streamId: 'stream-A',
    items: [
      {
        messageIndex: 0,
        loopNumber: 0,
        sentAtUtc: '2026-01-01T00:00:00Z',
        byteLength: 1,
        msgType: 'ADT^A01',
        ack: 'AA',
        ackFindings: findings,
      },
    ],
  })

  const mismatch = {
    messageIndex: 0,
    severity: 'Error',
    ruleName: 'ACK-ControlIdMismatch',
    segment: 'MSA',
    segmentOccurrence: 1,
    fieldIndex: 2,
    detail: "Acknowledgement names 'OTHER' in MSA-2, but the message sent was 'M1'.",
  }

  // The case the whole change exists for: the transport is happy, the code says AA, and the acknowledgement
  // is still wrong. A row rendering a plain "AA" here is one an operator scrolls straight past.
  it('marks a row whose acknowledgement has findings, rather than showing a bare AA', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})

    await act(async () => handlers.sent!(withFindings([mismatch])))

    expect(screen.getByText('AA (1!)')).toBeInTheDocument()
    expect(screen.queryByText('AA')).not.toBeInTheDocument()
  })

  it('leaves a clean acknowledgement reading as it always did', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})

    await act(async () => handlers.sent!(withFindings([])))

    expect(screen.getByText('AA')).toBeInTheDocument()
  })

  it('lists the findings in the detail pane when the row is opened', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await act(async () => handlers.sent!(withFindings([mismatch])))

    await act(async () => {
      fireEvent.click(screen.getByText('ADT^A01'))
    })

    expect(screen.getByLabelText('Severity filter')).toBeInTheDocument()
    expect(screen.getByText('ACK-ControlIdMismatch')).toBeInTheDocument()
    expect(screen.getByText(/MSA-2/)).toBeInTheDocument()
  })

  // A clean row must not put an empty findings table under the viewer — an always-present panel is one the
  // eye learns to skip, which costs exactly the case above.
  it('shows no findings panel for a clean acknowledgement', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await act(async () => handlers.sent!(withFindings([])))

    await act(async () => {
      fireEvent.click(screen.getByText('ADT^A01'))
    })

    // The panel's severity filter, not its empty-state text: 'No issues.' is one stray full stop away from
    // matching nothing, and an assertion that cannot fail is worse than no assertion. Planting an
    // always-rendered panel is what caught that.
    expect(screen.queryByLabelText('Severity filter')).not.toBeInTheDocument()
  })
})

describe('HL7 identity columns', () => {
  const push = (item: Record<string, unknown>) =>
    act(async () => {
      handlers.sent!({
        workspaceId: 'w1',
        streamId: 'stream-A',
        items: [
          {
            messageIndex: 0,
            loopNumber: 0,
            sentAtUtc: '2026-01-01T00:00:00Z',
            byteLength: 1,
            msgType: 'ADT^A01',
            ack: 'AA',
            ackFindings: [],
            controlId: 'MSGA1B2',
            patientId: 'PAT1234567',
            sender: 'SendApp|SendFac',
            receiver: 'RecvApp|RecvFac',
            messageTime: '2024-01-02T03:04:05Z',
            ...item,
          },
        ],
      })
    })

  // The column this whole change exists for: an ACK correlation finding names two control ids, and without
  // this the operator can see neither of them on the row it is complaining about.
  it('shows the control id by default, without being configured', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await push({})

    expect(headers()).toContain('Control ID')
    expect(screen.getByText('MSGA1B2')).toBeInTheDocument()
  })

  // Registered but opt-in: a second time column beside the wire time is useful when you are comparing them and
  // noise otherwise, so it must not appear until somebody asks for it.
  it('does not show the message time until it is configured', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await push({})

    expect(headers()).not.toContain('Message time')
  })

  it('shows the message time once configured, distinctly from the wire time', async () => {
    seedColumns('simulator', ['time', 'messageTime'])
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await push({})

    // Two time columns whose labels cannot be mistaken for each other — the reason `columns.time` was split
    // into per-direction keys rather than left as a bare "Time" beside "Message time".
    expect(headers()).toEqual(['Sent', 'Message time'])
    // Different instants: 2026 on the wire, 2024 in the message. A wiring mistake feeding one into both would
    // render the same cell twice, which asserting a single value would not catch.
    const cells = Array.from(document.querySelectorAll('tbody td')).map((td) => td.textContent)
    expect(cells[0]).not.toEqual(cells[1])
  })

  // The sentinel trap, at the far end of the wire. The backend sends null rather than a year-0001 timestamp
  // or the arrival instant; this is the half that has to render it as absent rather than as "Invalid Date".
  it('renders an em dash when the message carries no timestamp', async () => {
    seedColumns('simulator', ['messageTime'])
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await push({ messageTime: null })

    expect(screen.getByText('—')).toBeInTheDocument()
  })
})

describe('HL7 routing columns', () => {
  const push = (item: Record<string, unknown>) =>
    act(async () => {
      handlers.sent!({
        workspaceId: 'w1',
        streamId: 'stream-A',
        items: [
          {
            messageIndex: 0,
            loopNumber: 0,
            sentAtUtc: '2026-01-01T00:00:00Z',
            byteLength: 1,
            msgType: 'ADT^A01',
            ack: 'AA',
            ackFindings: [],
            controlId: 'MSGA1B2',
            messageTime: '2024-01-02T03:04:05Z',
            patientId: 'PAT1234567',
            sender: 'SendApp|SendFac',
            receiver: 'RecvApp|RecvFac',
            ...item,
          },
        ],
      })
    })

  // The parity gap this increment closes: the Receiver has shown a sender since it existed, and the Simulator
  // showed nothing at all about who a message claimed to be from.
  it('shows the sender on the Simulator by default, which it never did before', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await push({})

    expect(headers()).toContain('Sender')
    expect(screen.getByText('SendApp|SendFac')).toBeInTheDocument()
  })

  // Registered but opt-in: "who was it addressed to" is a routing-debugging question, and shown by default it
  // would widen every table to answer something rarely asked.
  it('does not show the receiver until it is configured', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await push({})

    expect(headers()).not.toContain('Receiver')
    expect(screen.queryByText('RecvApp|RecvFac')).not.toBeInTheDocument()
  })

  it('shows the receiver once configured, distinctly from the sender', async () => {
    seedColumns('simulator', ['sender', 'receiver'])
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await push({})

    expect(headers()).toEqual(['Sender', 'Receiver'])
    // Different pairs: a wiring mistake feeding MSH-3/4 into both would render the same cell twice, which
    // asserting a single value would not catch.
    expect(screen.getByText('SendApp|SendFac')).toBeInTheDocument()
    expect(screen.getByText('RecvApp|RecvFac')).toBeInTheDocument()
  })
})

describe('patient identifier column', () => {
  const push = () =>
    act(async () => {
      handlers.sent!({
        workspaceId: 'w1',
        streamId: 'stream-A',
        items: [
          {
            messageIndex: 0,
            loopNumber: 0,
            sentAtUtc: '2026-01-01T00:00:00Z',
            byteLength: 1,
            msgType: 'ADT^A01',
            ack: 'AA',
            ackFindings: [],
            controlId: 'MSGA1B2',
            messageTime: '2024-01-02T03:04:05Z',
            patientId: 'PAT1234567',
            sender: 'SendApp|SendFac',
            receiver: 'RecvApp|RecvFac',
          },
        ],
      })
    })

  // The only column here that identifies a person, so it stays off until asked for.
  it('is absent until configured', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await push()

    expect(headers()).not.toContain('Patient ID')
    expect(screen.queryByText('PAT1234567')).not.toBeInTheDocument()
  })

  it('shows the identifier in full by default once configured', async () => {
    seedColumns('simulator', ['patientId'])
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await push()

    expect(screen.getByText('PAT1234567')).toBeInTheDocument()
  })

  it('masks the identifier when the policy says so, keeping a trailing fragment', async () => {
    localStorage.setItem(
      'synapticlens.settings',
      JSON.stringify({
        version: 1,
        hl7: { patientIdDisplay: 'masked', simulator: { feedColumns: ['patientId'] } },
      }),
    )
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await push()

    expect(screen.getByText('••••••4567')).toBeInTheDocument()
    expect(screen.queryByText('PAT1234567')).not.toBeInTheDocument()
  })
})

describe('feed memoization', () => {
  it('does not re-render the selected feed when an unrelated stream receives a batch', async () => {
    // `MessageFeed` is `memo`-wrapped, and the per-stream bucketing exists so an unrelated stream's batch
    // leaves the selected stream's `rows` referentially untouched. That only pays off if the feed's *other*
    // props are stable too — an inline `onRowClick` or a freshly-built `headerExtra` defeats the memo just as
    // completely, and nothing else in this suite would notice.
    //
    // A column's `value` is only called while the table is rendering, so counting its calls counts renders.
    const typeColumn = SENT_COLUMNS.find((c) => c.id === 'type')!
    const value = vi.spyOn(typeColumn, 'value')

    renderView(
      <LiveStreamView
        workspaceId="w1"
        streamId="stream-A"
        streams={[
          { streamId: 'stream-A', name: 'Alpha' },
          { streamId: 'stream-B', name: 'Bravo' },
        ]}
      />,
    )
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01'))
    })
    expect(value).toHaveBeenCalled() // the selected stream did render

    value.mockClear()
    await act(async () => {
      handlers.sent!(sent('stream-B', '2026-01-01T00:00:01Z', 'ORU^R01'))
    })

    expect(value).not.toHaveBeenCalled()
    value.mockRestore()
  })
})

describe('feed filtering', () => {
  // The box is selected by its stable test id, never by its translated accessible name.
  const filterBox = () => screen.getByTestId('feed-filter')
  const type = (query: string) => fireEvent.change(filterBox(), { target: { value: query } })

  it('narrows the sent feed to matching rows, and restores them when cleared', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01'))
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:01Z', 'ORU^R01', 1))
    })

    type('oru')
    expect(screen.queryByText('ADT^A01')).not.toBeInTheDocument()
    expect(screen.getByText('ORU^R01')).toBeInTheDocument()

    type('')
    expect(screen.getByText('ADT^A01')).toBeInTheDocument()
    expect(screen.getByText('ORU^R01')).toBeInTheDocument()
  })

  it('narrows the received feed too — the parity half', async () => {
    // The Receiver is not a second implementation: both views drive the same shared hook. This asserts the
    // wiring, which is the part that can be forgotten on one side.
    renderView(<ReceivedStreamView workspaceId="w1" receiverId="recv-A" receivers={[]} />)
    await act(async () => {})
    await act(async () => {
      handlers.received!({
        workspaceId: 'w1',
        receiverId: 'recv-A',
        items: [
          {
            index: 0,
            receivedAtUtc: '2026-01-01T00:00:00Z',
            sender: 'DeviceA',
            msgType: 'ADT^A01',
            byteLength: 1,
            ack: 'AA',
          },
          {
            index: 1,
            receivedAtUtc: '2026-01-01T00:00:01Z',
            sender: 'DeviceB',
            msgType: 'ORU^R01',
            byteLength: 1,
            ack: 'AA',
          },
        ],
      })
    })

    type('deviceb')
    expect(screen.queryByText('DeviceA')).not.toBeInTheDocument()
    expect(screen.getByText('DeviceB')).toBeInTheDocument()
  })

  it('requires every term to match, across columns', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01'))
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:01Z', 'ORU^R01', 1))
    })

    // 'sendapp' is in every row's Sender; 'adt' only in the first.
    type('sendapp adt')
    expect(screen.getByText('ADT^A01')).toBeInTheDocument()
    expect(screen.queryByText('ORU^R01')).not.toBeInTheDocument()

    type('sendapp nothinghere')
    expect(screen.queryByText('ADT^A01')).not.toBeInTheDocument()
  })

  it('reports matched-of-total, and says so when nothing matches', async () => {
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01'))
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:01Z', 'ORU^R01', 1))
    })

    expect(screen.getByText('2 messages')).toBeInTheDocument()

    type('oru')
    expect(screen.getByText('1 of 2 messages')).toBeInTheDocument()

    type('zzz')
    expect(screen.getByText('0 of 2 messages')).toBeInTheDocument()
    expect(screen.getByText('No messages match the filter')).toBeInTheDocument()
  })

  it('searches only the columns that are visible', async () => {
    // Hiding a column takes its content out of the search, which is what makes "filter what you can see" a
    // rule rather than a slogan — and gives the user a way to narrow the scope with a control they have.
    seedColumns('simulator', ['type'])
    renderView(<LiveStreamView workspaceId="w1" streamId="stream-A" streams={[]} />)
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'ADT^A01'))
    })

    type('adt') // the visible Type column
    expect(screen.getByText('ADT^A01')).toBeInTheDocument()

    type('sendapp') // the Sender column, present in the row but not on screen
    expect(screen.queryByText('ADT^A01')).not.toBeInTheDocument()
  })

  it('finds a match held beyond the aggregate view’s merge window', async () => {
    // **The test that pins where the filter is applied.** `mergeFeedBuckets` slices each bucket to FEED_CAP
    // *before* sorting, so an aggregate view can only ever render the newest 1000 rows. Here stream-A's one
    // old message sits behind a full 1000 newer ones from stream-B: unfiltered it is outside the window and
    // genuinely not rendered, yet a search must still find it, because the retention policy says it is held.
    //
    // Filtering after the merge would pass every other test in this block and fail only this one.
    seedColumns('simulator', ['type']) // one column, so the 1000-row assertion below stays cheap
    renderView(
      <LiveStreamView
        workspaceId="w1"
        streamId="stream-A"
        streams={[
          { streamId: 'stream-A', name: 'Alpha' },
          { streamId: 'stream-B', name: 'Bravo' },
        ]}
      />,
    )
    await act(async () => {})
    await act(async () => {
      handlers.sent!(sent('stream-A', '2026-01-01T00:00:00Z', 'NEEDLE^X01'))
      handlers.sent!({
        workspaceId: 'w1',
        streamId: 'stream-B',
        items: Array.from({ length: 1000 }, (_, i) => ({
          ...sent('stream-B', '2026-01-01T00:00:00Z', 'HAY^Y01').items[0],
          messageIndex: i,
          // Every one of them newer than stream-A's, so the merge's cap drops stream-A's row first.
          sentAtUtc: `2026-01-02T00:00:${String(i % 60).padStart(2, '0')}.${String(i).padStart(3, '0')}Z`,
        })),
      })
    })

    fireEvent.click(screen.getByLabelText('All streams'))
    // Precondition: it really is outside the window, so the assertion below is about the filter and not
    // about the row simply being present all along.
    expect(screen.queryByText('NEEDLE^X01')).not.toBeInTheDocument()

    type('needle')
    expect(screen.getByText('NEEDLE^X01')).toBeInTheDocument()
  })
})
