import axios, { type AxiosInstance } from 'axios'
import type { paths } from './schema'
import type { TransportOptions } from '../shared/transportDefaults.js'
import type { Hl7StandardSetting } from '../settings/settingsContext.js'
import { BackendUnavailableError } from './unreachable.js'

// Extract the application/json request-body / 200-response type for an operation from the generated contract.
type JsonBody<T> = T extends { requestBody: { content: { 'application/json': infer B } } }
  ? B
  : never
type JsonRes<T> = T extends { responses: { 200: { content: { 'application/json': infer R } } } }
  ? R
  : never

type StreamBody = JsonBody<paths['/api/streams']['post']>
type ScheduleBody = JsonBody<paths['/api/streams/{id}/schedule']['post']>
type ChangeSourceBody = JsonBody<paths['/api/streams/{id}/source']['post']>
type SaveLibraryBody = JsonBody<paths['/api/library/save']['post']>
type StartReceiverBody = JsonBody<paths['/api/receivers']['post']>
export type GenerateBody = JsonBody<paths['/api/generate']['post']>

let client: AxiosInstance | null = null
let baseURL: string | null = null
let apiToken: string | null = null

// Resolve the backend base URL. In Electron the main process supplies the dynamic port; in the
// browser/dev fallback we read VITE_API_PORT (or default 5080) so the UI runs against `dotnet run`.
//
// **In Electron a missing port is an answer, not a gap to fill.** It means the API did not start, and the
// fallback port belongs to whatever else happens to listen there — so this refuses, and nothing is cached, which
// keeps the refusal honest for as long as the backend is absent.
export async function resolveBaseUrl(): Promise<string> {
  if (baseURL) return baseURL
  const bridge = typeof window !== 'undefined' ? window.synapticLens : undefined
  if (bridge?.getBackendPort) {
    const port = await bridge.getBackendPort()
    if (!port) throw new BackendUnavailableError()
    baseURL = `http://127.0.0.1:${port}`
  } else {
    baseURL = `http://127.0.0.1:${import.meta.env.VITE_API_PORT || 5080}`
  }
  return baseURL
}

/**
 * The token every API request must present. In Electron it comes from the main process, which read it from the
 * API's standard output; in the browser/dev fallback it comes from `VITE_API_TOKEN` in `app/.env.local`, copied
 * from that same output — the token is minted per launch, so it changes each time the API restarts.
 *
 * Deliberately not obtainable over HTTP: an endpoint that handed it out would defeat the point of having it.
 */
export async function resolveApiToken(): Promise<string> {
  if (apiToken) return apiToken
  let token: string | null = null
  if (typeof window !== 'undefined' && window.synapticLens?.getApiToken) {
    token = await window.synapticLens.getApiToken()
  }
  apiToken = token || import.meta.env.VITE_API_TOKEN || ''
  return apiToken
}

async function api(): Promise<AxiosInstance> {
  if (client) return client
  const base = await resolveBaseUrl()
  const token = await resolveApiToken()
  client = axios.create({
    baseURL: base,
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
  })
  return client
}

// Thin helpers used across workspaces. Both request bodies and responses are typed from the OpenAPI
// contract (`schema.d.ts`, regenerated with `npm run api:types`). Void endpoints return the raw axios response.
export const Api = {
  // workspaces
  createWorkspace: async (type: string, displayName: string) =>
    (await api())
      .post<JsonRes<paths['/api/workspaces']['post']>>('/api/workspaces', { type, displayName })
      .then((r) => r.data),
  listWorkspaces: async () =>
    (await api())
      .get<JsonRes<paths['/api/workspaces']['get']>>('/api/workspaces')
      .then((r) => r.data),
  renameWorkspace: async (id: string, displayName: string) =>
    (await api())
      .patch<JsonRes<paths['/api/workspaces/{id}']['patch']>>(`/api/workspaces/${id}`, {
        displayName,
      })
      .then((r) => r.data),
  closeWorkspace: async (id: string) => (await api()).delete(`/api/workspaces/${id}`),

  // source library
  importContent: async (content: string, name?: string, standard?: Hl7StandardSetting) =>
    (await api())
      .post<JsonRes<paths['/api/templates']['post']>>('/api/templates', { content, name, standard })
      .then((r) => r.data),
  importFromFile: async (filePath: string, standard?: Hl7StandardSetting) =>
    (await api())
      .post<JsonRes<paths['/api/templates']['post']>>('/api/templates', { filePath, standard })
      .then((r) => r.data),
  listTemplates: async () =>
    (await api())
      .get<JsonRes<paths['/api/templates']['get']>>('/api/templates')
      .then((r) => r.data),
  // Checks an existing source against `standard` — which need not be the one it was imported under. The
  // library list only carries counts, so this is the only way to read the findings themselves.
  validateTemplate: async (templateId: string, standard?: Hl7StandardSetting) =>
    (await api())
      .post<JsonRes<paths['/api/templates/{id}/validate']['post']>>(
        `/api/templates/${templateId}/validate`,
        { standard },
      )
      .then((r) => r.data),
  // The rollup half of examining a set: per-message-type pass/fail and the devices behind failures, which the
  // per-message findings cannot supply — a ValidationResult carries no message type or sender.
  analyse: async (sourceId: string, standard?: Hl7StandardSetting) =>
    (await api())
      .post<JsonRes<paths['/api/analysis']['post']>>('/api/analysis', { sourceId, standard })
      .then((r) => r.data),
  templateMessage: async (templateId: string, index: number) =>
    (await api())
      .get<JsonRes<paths['/api/templates/{id}/messages/{index}']['get']>>(
        `/api/templates/${templateId}/messages/${index}`,
      )
      .then((r) => r.data),

  // generator
  generate: async (body: GenerateBody) =>
    (await api())
      .post<JsonRes<paths['/api/generate']['post']>>('/api/generate', body)
      .then((r) => r.data),
  // The conformance vocabulary a target is assembled from, and what each choice in it implies. A GET, unlike the
  // two target-aware endpoints around it: it takes no target and answers the same thing on every call.
  //
  // Served rather than mirrored here, so the picker's list cannot claim a profile the validator does not
  // implement — and because three of the facts it renders (a profile's required layer, the HL7 version it is
  // defined over, its transactions) exist nowhere in the frontend.
  profileCatalogue: async () =>
    (await api())
      .get<JsonRes<paths['/api/hl7/profiles']['get']>>('/api/hl7/profiles')
      .then((r) => r.data),

  // Target-aware: a profile pins MSH-9 to its own transactions, so what can be synthesized narrows with the
  // conformance target. A POST because the target is a structured object — it reads, and changes nothing.
  generatableTypes: async (standard?: Hl7StandardSetting) =>
    (await api())
      .post<JsonRes<paths['/api/generate/message-types']['post']>>('/api/generate/message-types', {
        standard,
      })
      .then((r) => r.data),

  // Which standard optional segments the target's profiles publish a position for but do not require, for this
  // message type. Narrows by both, and a caller is expected to read it rather than mirror the rule behind it.
  //
  // Both keys are passed explicitly, unlike `generatableTypes` above: this request body is required and its
  // `standard` is a required property whose value may be null, so an omitted key is not the same as a null one.
  optionalSegments: async (msgType: string, standard?: Hl7StandardSetting) =>
    (await api())
      .post<JsonRes<paths['/api/generate/optional-segments']['post']>>(
        '/api/generate/optional-segments',
        { standard: standard ?? null, msgType },
      )
      .then((r) => r.data),

  // message library folder (hl7.simulator.libraryPath)
  listLibrary: async (path: string) =>
    (await api())
      .get<JsonRes<paths['/api/library']['get']>>('/api/library', { params: { path } })
      .then((r) => r.data),
  saveToLibrary: async (body: SaveLibraryBody) =>
    (await api())
      .post<JsonRes<paths['/api/library/save']['post']>>('/api/library/save', body)
      .then((r) => r.data),
  // Folder and name rather than a path: the backend reduces the name to its leaf, so a delete cannot name a
  // file outside the library folder. Same shape as the save above.
  deleteLibraryFile: async (dir: string, fileName: string) =>
    (await api())
      .delete<JsonRes<paths['/api/library']['delete']>>('/api/library', {
        params: { dir, fileName },
      })
      .then((r) => r.data),

  // simulator
  createStream: async (body: StreamBody) =>
    (await api())
      .post<JsonRes<paths['/api/streams']['post']>>('/api/streams', body)
      .then((r) => r.data),
  listStreams: async (workspaceId: string) =>
    (await api())
      .get<JsonRes<paths['/api/streams']['get']>>('/api/streams', { params: { workspaceId } })
      .then((r) => r.data),
  connectStream: async (id: string, transport: TransportOptions) =>
    (await api()).post(`/api/streams/${id}/connect`, transport),
  // Repoints a stream at a different source, re-applying substitutions and rebuilding its schedule from the
  // timing it already had. Refused (400) while the stream is live, so callers stop it first.
  changeStreamSource: async (id: string, body: ChangeSourceBody) =>
    (await api())
      .post<JsonRes<paths['/api/streams/{id}/source']['post']>>(`/api/streams/${id}/source`, body)
      .then((r) => r.data),
  scheduleStream: async (id: string, options: ScheduleBody) =>
    (await api())
      .post<JsonRes<paths['/api/streams/{id}/schedule']['post']>>(
        `/api/streams/${id}/schedule`,
        options,
      )
      .then((r) => r.data),
  deleteStream: async (id: string) => (await api()).delete(`/api/streams/${id}`),
  startStream: async (id: string) => (await api()).post(`/api/streams/${id}/start`),
  pauseStream: async (id: string) => (await api()).post(`/api/streams/${id}/pause`),
  resumeStream: async (id: string) => (await api()).post(`/api/streams/${id}/resume`),
  stopStream: async (id: string) => (await api()).post(`/api/streams/${id}/stop`),
  startAllStreams: async (workspaceId: string) =>
    (await api()).post('/api/streams/start-all', null, { params: { workspaceId } }),
  stopAllStreams: async (workspaceId: string) =>
    (await api()).post('/api/streams/stop-all', null, { params: { workspaceId } }),
  // What each stream of the workspace has recently sent — the feed's read-back after a connection that was not up.
  streamFeed: async (workspaceId: string) =>
    (await api())
      .get<JsonRes<paths['/api/streams/feed']['get']>>('/api/streams/feed', {
        params: { workspaceId },
      })
      .then((r) => r.data),
  // `controlId` is the id the feed row says its send carried, so the message comes back as that send went out —
  // a stream issuing fresh control ids stores each message once but sends it under a new MSH-10 every time.
  streamMessage: async (id: string, index: number, controlId?: string) =>
    (await api())
      .get<JsonRes<paths['/api/streams/{id}/messages/{index}']['get']>>(
        `/api/streams/${id}/messages/${index}`,
        { params: controlId ? { controlId } : undefined },
      )
      .then((r) => r.data),

  // receiver
  startReceiver: async (workspaceId: string, options: StartReceiverBody['options']) =>
    (await api())
      .post<JsonRes<paths['/api/receivers']['post']>>('/api/receivers', { workspaceId, options })
      .then((r) => r.data),
  listReceivers: async (workspaceId: string) =>
    (await api())
      .get<JsonRes<paths['/api/receivers']['get']>>('/api/receivers', { params: { workspaceId } })
      .then((r) => r.data),
  removeReceiver: async (id: string) => (await api()).delete(`/api/receivers/${id}`),
  // Per-receiver lifecycle. `startReceiver` (above) creates a new one; these start/stop an existing one by id.
  startReceiverById: async (id: string) => (await api()).post(`/api/receivers/${id}/start`),
  stopReceiver: async (id: string) => (await api()).post(`/api/receivers/${id}/stop`),
  // Replace a stopped receiver's connection in place (keeps its id + capture).
  reconfigureReceiver: async (id: string, transport: TransportOptions) =>
    (await api()).post(`/api/receivers/${id}/reconfigure`, transport),
  startAllReceivers: async (workspaceId: string) =>
    (await api()).post('/api/receivers/start-all', null, { params: { workspaceId } }),
  stopAllReceivers: async (workspaceId: string) =>
    (await api()).post('/api/receivers/stop-all', null, { params: { workspaceId } }),
  promoteCapture: async (id: string, standard?: Hl7StandardSetting) =>
    (await api())
      .post<JsonRes<paths['/api/receivers/{id}/promote']['post']>>(`/api/receivers/${id}/promote`, {
        standard,
      })
      .then((r) => r.data),
  // What each receiver of the workspace has recently received — `streamFeed`'s counterpart.
  receiverFeed: async (workspaceId: string) =>
    (await api())
      .get<JsonRes<paths['/api/receivers/feed']['get']>>('/api/receivers/feed', {
        params: { workspaceId },
      })
      .then((r) => r.data),
  receiverMessage: async (id: string, index: number) =>
    (await api())
      .get<JsonRes<paths['/api/receivers/{id}/messages/{index}']['get']>>(
        `/api/receivers/${id}/messages/${index}`,
      )
      .then((r) => r.data),

  // certs
  certificates: async () =>
    (await api())
      .get<JsonRes<paths['/api/certificates']['get']>>('/api/certificates')
      .then((r) => r.data),
}
