import { transportLabel } from './transportLabels.js'

/** Which sentence describes a listener's reach, and what it needs filled in. */
export type ListenDescription =
  | { key: 'thisMachine'; params: { protocol: string; port: number } }
  | { key: 'everyInterface'; params: { protocol: string; port: number } }
  | { key: 'address'; params: { protocol: string; port: number; address: string } }

const WILDCARDS = ['+', '*']

/**
 * Where a listener configured this way will be reachable, as an i18n key and its parameters.
 *
 * Reads `host` the way the backend's `ServerBinding` does (spec-conformance.md §5.5): empty or `localhost` is this
 * machine only, a wildcard is every interface, anything else is the address given. Restated here rather than asked
 * of the backend because it describes a form not yet submitted; an address the backend would refuse is still
 * described as given, and starting it is where the refusal is said.
 */
export function listenDescription(transport: {
  host: string | null
  port: number
  protocol: string
}): ListenDescription {
  const host = (transport.host ?? '').trim()
  const common = { protocol: transportLabel(transport.protocol), port: transport.port }
  if (host === '' || host.toLowerCase() === 'localhost') {
    return { key: 'thisMachine', params: common }
  }
  if (WILDCARDS.includes(host)) {
    return { key: 'everyInterface', params: common }
  }
  return { key: 'address', params: { ...common, address: host } }
}
