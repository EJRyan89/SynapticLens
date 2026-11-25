import type { Page } from '@playwright/test'

/**
 * Read-only access to the running app's own backend.
 *
 * The suite's boundary is the Electron UI, and every *action* a flow takes goes through the window. This is for
 * **assertions the UI does not surface**: the received-message feed has no MSH-10 column yet (it is an open
 * UI/UX item), so the control ids that carry the round-trip oracle are not on screen to read. Polling by clicking
 * feed rows would be worse — `Pair.observed()` is called repeatedly and must stay side-effect free, and clicking
 * changes the selection.
 *
 * The port and the token both come from the app itself via the preload bridge, so this talks to the instance
 * actually under test rather than to a guessed port — and, since the API refuses an unauthenticated request,
 * there is no longer any way to reach a *different* instance by accident.
 */

/** Where the app's backend is, and what it takes to talk to it. */
export interface Backend {
  readonly port: number
  readonly token: string
}

/**
 * The running app's own backend, addressed the way a real caller addresses it.
 *
 * Both facts travel together deliberately. The API now refuses a request that carries no token, and a helper
 * taking a bare port would let a call site supply one and forget the other — a 401 surfacing as whatever
 * assertion happened to run next. As one object, the compiler catches it.
 *
 * Read through the window because that is the only route: the token is announced on the API's standard output,
 * and that pipe belongs to the Electron main process rather than to this suite.
 */
export async function backend(window: Page): Promise<Backend> {
  return window.evaluate(async () => {
    // `window.synapticLens` is typed in src/global.d.ts, which is outside this project's tsconfig.
    const bridge = (
      window as unknown as {
        synapticLens: {
          getBackendPort: () => Promise<number>
          getApiToken: () => Promise<string>
        }
      }
    ).synapticLens
    return { port: await bridge.getBackendPort(), token: await bridge.getApiToken() }
  })
}

async function getJson<T>(api: Backend, path: string): Promise<T> {
  const res = await fetch(`http://127.0.0.1:${api.port}${path}`, {
    headers: { Authorization: `Bearer ${api.token}` },
  })
  if (!res.ok) {
    throw new Error(`GET ${path} -> ${res.status} ${res.statusText}`)
  }
  return (await res.json()) as T
}

interface Workspace {
  readonly workspaceId: string
  readonly type: 'Simulator' | 'Receiver'
}

interface ReceiverDescriptor {
  readonly receiverId: string
  readonly messagesReceived: number
}

/** The id of the single open workspace of `type` — the receiver endpoints are workspace-scoped. */
export async function workspaceIdOf(api: Backend, type: Workspace['type']): Promise<string> {
  const all = await getJson<Workspace[]>(api, '/api/workspaces')
  const matching = all.filter((w) => w.type === type)
  if (matching.length !== 1) {
    throw new Error(`Expected exactly one ${type} workspace, found ${matching.length}.`)
  }
  return matching[0]!.workspaceId
}

interface MessageDetail {
  readonly raw: string
}

/** Every receiver in a workspace, as the backend sees it. */
export const receivers = (api: Backend, workspaceId: string): Promise<ReceiverDescriptor[]> =>
  getJson<ReceiverDescriptor[]>(api, `/api/receivers?workspaceId=${workspaceId}`)

interface StreamDescriptor {
  readonly streamId: string
  readonly name: string
}

/** The id of the named stream in a workspace. */
export async function streamIdOf(api: Backend, workspaceId: string, name: string): Promise<string> {
  const all = await getJson<StreamDescriptor[]>(api, `/api/streams?workspaceId=${workspaceId}`)
  const match = all.find((s) => s.name === name)
  if (!match) {
    throw new Error(`No stream named "${name}" in workspace ${workspaceId}.`)
  }
  return match.streamId
}

/**
 * Start a stream and wait for the request itself to come back.
 *
 * The one assertion the UI genuinely cannot make. Clicking Start fires the request and returns; the row then
 * updates from a SignalR event, so a start that *never responds* looks identical on screen to one that answered
 * instantly. That is not hypothetical — a Server-role start that awaits its first peer does exactly that, and a
 * UI-only flow passes against it.
 *
 * The abort turns a hang into a named failure instead of a test-wide timeout with no cause attached.
 */
export async function startStreamAndAwaitResponse(api: Backend, streamId: string): Promise<void> {
  const res = await fetch(`http://127.0.0.1:${api.port}/api/streams/${streamId}/start`, {
    method: 'POST',
    headers: { Authorization: `Bearer ${api.token}` },
    signal: AbortSignal.timeout(15_000),
  })
  if (!res.ok) {
    throw new Error(`POST /api/streams/${streamId}/start -> ${res.status} ${res.statusText}`)
  }
}

/**
 * The MSH-10 control ids of everything a receiver has captured.
 *
 * Extracted by a raw field split rather than parsed: `split('|')` puts MSH-10 at index 9, unlike
 * `ParsedMessage`, whose parser inserts the separator at index 1 so MSH-N lines up with index N. Deliberately
 * not "fixed" to match — a test that reimplements the parser is testing itself.
 */
export async function capturedControlIds(
  api: Backend,
  receiverId: string,
  count: number,
): Promise<string[]> {
  const ids: string[] = []
  for (let index = 0; index < count; index++) {
    const detail = await getJson<MessageDetail>(
      api,
      `/api/receivers/${receiverId}/messages/${index}`,
    )
    ids.push((detail.raw.split('\r')[0] ?? '').split('|')[9] ?? '')
  }
  return ids
}
