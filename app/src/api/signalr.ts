import * as signalR from '@microsoft/signalr'
import { resolveApiToken, resolveBaseUrl } from './http.js'
import { reportError } from '../shared/reportError.js'

/**
 * Where the one hub connection is, for the status banner.
 *
 * `idle` until something subscribes. `reconnecting` while the client's automatic retries run; `disconnected` once
 * they give up, or when a start fails — after which nothing retries on its own, and `reconnect()` is the way back.
 * A feed whose connection dropped looks exactly like a feed with nothing to show, so this state is the only way
 * the difference reaches the screen.
 */
export type LiveState = 'idle' | 'connecting' | 'connected' | 'reconnecting' | 'disconnected'

let liveState: LiveState = 'idle'
const stateListeners = new Set<() => void>()
const connectedListeners = new Set<() => void>()

function setLiveState(next: LiveState) {
  liveState = next
  for (const listener of stateListeners) listener()
}

/** The connection's state now. Pairs with `subscribeLiveState` for `useSyncExternalStore`. */
export const getLiveState = (): LiveState => liveState

/** Be told of every change of state. Returns the unsubscribe. */
export function subscribeLiveState(listener: () => void): () => void {
  stateListeners.add(listener)
  return () => stateListeners.delete(listener)
}

/**
 * Be told on every transition to connected — the first included. Whatever was pushed while the connection was not
 * up is lost, because the hub does not replay, and that is as true before the first connection as during a drop: a
 * stream can send while the renderer is still negotiating. So a view that keeps state from events re-reads it
 * here. Returns the unsubscribe.
 */
export function onConnected(listener: () => void): () => void {
  connectedListeners.add(listener)
  return () => connectedListeners.delete(listener)
}

function connected() {
  setLiveState('connected')
  for (const listener of connectedListeners) listener()
}

let building: Promise<signalR.HubConnection> | null = null
let starting: Promise<void> | null = null

/**
 * The one connection, built on first use and kept for the app's lifetime.
 *
 * **Built and started are separate on purpose.** A subscription registers its handler on the built connection
 * whatever state it is in, and handlers survive a restart — so a start that fails is the `disconnected` state, and
 * `reconnect()` restarts this same connection with every handler still on it. Caching the start promise instead
 * would make one failed start reject every later subscription, silently and for the app's lifetime.
 */
function hub(): Promise<signalR.HubConnection> {
  building ??= (async () => {
    const base = await resolveBaseUrl()
    const conn = new signalR.HubConnectionBuilder()
      // `accessTokenFactory` rather than a header, because the two transports carry it differently and only
      // this covers both: negotiate sends `Authorization: Bearer`, while the WebSocket — which cannot set
      // headers at all — appends `access_token` to the query string. It is re-read on reconnect, so the
      // connection survives a value that changed.
      .withUrl(`${base}/hubs/toolbox`, {
        accessTokenFactory: () => resolveApiToken(),
        // The client sends credentials by default, and the API's CORS policy deliberately allows none (nothing
        // here uses cookies). Left on, the negotiate fails CORS from every http origin and no live event
        // ever arrives — quietly, since the UI simply stops updating.
        withCredentials: false,
      })
      .withAutomaticReconnect()
      .build()
    conn.onreconnecting(() => setLiveState('reconnecting'))
    conn.onreconnected(() => connected())
    conn.onclose(() => setLiveState('disconnected'))
    return conn
  })().catch((err: unknown) => {
    // Not cached: a backend that was absent at first use may be present at the next.
    building = null
    throw err
  })
  return building
}

/** Start the connection if it is down; one start at a time. Resolves once connected, rejects if it could not. */
function start(conn: signalR.HubConnection): Promise<void> {
  if (conn.state !== signalR.HubConnectionState.Disconnected) return starting ?? Promise.resolve()
  setLiveState('connecting')
  starting ??= conn
    .start()
    .then(connected, (err: unknown) => {
      setLiveState('disconnected')
      throw err
    })
    .finally(() => {
      starting = null
    })
  return starting
}

/**
 * Restart the connection after it gave up. The status banner's Reconnect button. Resolves either way: a failed
 * attempt leaves the state `disconnected`, which is what the banner shows, and is reported for diagnosis.
 */
export async function reconnect(): Promise<void> {
  try {
    await start(await hub())
  } catch (err: unknown) {
    reportError('reconnecting to live updates failed', err)
  }
}

type WorkspaceId = string | null | undefined

/**
 * Subscribe to a hub event, filtered to a workspaceId (all SynapticLens events carry one).
 * Returns an unsubscribe function.
 */
async function on(
  eventName: string,
  workspaceId: WorkspaceId,
  handler: (payload: unknown) => void,
): Promise<() => void> {
  const conn = await hub()
  const wrapped = (payload: unknown) => {
    const eventWs = (payload as { workspaceId?: string } | null)?.workspaceId
    if (!workspaceId || eventWs === workspaceId) handler(payload)
  }
  conn.on(eventName, wrapped)
  // Not awaited: the handler is in place either way, and a start that fails is the `disconnected` state's to
  // show — the banner's Reconnect is the way back, and this subscription is already on the connection it restarts.
  start(conn).catch((err: unknown) => reportError('connecting to live updates failed', err))
  return () => conn.off(eventName, wrapped)
}

/**
 * Manage a set of async hub subscriptions for the lifetime of a React effect, safe against StrictMode's
 * double-mount. Each `on*()` returns a Promise of an unsubscribe fn; because that resolves *after* the
 * effect body runs, a naive cleanup can fire while the promise is still pending and fail to unsubscribe —
 * leaving a stale handler attached so every event is handled twice (duplicate feed rows). This tracks each
 * subscription and, if cleanup already ran, unsubscribes it the moment it resolves.
 *
 * Usage: `useEffect(() => trackSubscriptions([ onMessagesSent(ws, handler) ]), [ws])`.
 */
export function trackSubscriptions(subscriptions: Promise<() => void>[]): () => void {
  let cancelled = false
  const offs: (() => void)[] = []
  for (const p of subscriptions) {
    p.then((off) => {
      if (cancelled) off()
      else offs.push(off)
      // A subscription that never resolves leaves the view silently empty — no rows, no error, nothing to
      // distinguish it from an idle stream. Reporting it is the difference between a confusing UI and a
      // debuggable one.
    }).catch((err: unknown) => reportError('subscribing to a live feed failed', err))
  }
  return () => {
    cancelled = true
    for (const off of offs) off()
  }
}

// Typed convenience subscriptions. Hub-event payload shapes aren't in the OpenAPI contract (SignalR is
// separate), so the caller supplies the expected type: onMessagesReceived<MyBatch>(ws, handler).
const sub =
  (event: string) =>
  <T = unknown>(ws: WorkspaceId, h: (payload: T) => void) =>
    on(event, ws, h as (payload: unknown) => void)

export const onMessagesSent = sub('MessagesSent')
export const onMessagesReceived = sub('MessagesReceived')
export const onReceiverStatus = sub('ReceiverStatus')
export const onStreamComplete = sub('StreamComplete')
export const onStreamError = sub('StreamError')
// A Server-role stream binds its socket and then waits for a peer, so this is the only signal that arrives
// while the operator still needs to know where to connect — starting such a stream does not return until they do.
export const onStreamListening = sub('StreamListening')

/**
 * The source library changed — something was imported, generated or promoted, in this tab or another.
 *
 * The one event with no workspace: the library is app-global and every open tab's Sources list is a copy of it,
 * so it is subscribed unfiltered rather than through `sub`, whose per-tab filter is the point of every other event.
 */
export const onSourcesChanged = (handler: () => void) => on('SourcesChanged', null, handler)
