// Display labels for transport enum values. The backend enums are PascalCase (Protocol.Tcp, Framing.Mllp)
// per the constants convention, and those tokens are the wire/JSON contract — so this maps only the *display*
// text to proper acronym casing. Non-acronym values (Raw, Client, Server) pass through unchanged.
const LABELS: Record<string, string> = {
  Tcp: 'TCP',
  Udp: 'UDP',
  Http: 'HTTP',
  Mllp: 'MLLP',
}

export const transportLabel = (token: string): string => LABELS[token] ?? token

/**
 * How a receiver is identified in the UI. Receivers have no user-given name (unlike streams, which carry
 * `StreamDescriptor.name`), so protocol/role/port is the identity — used by the receiver list and by the
 * aggregate feed's source column, from here so the two cannot drift apart.
 */
export const receiverLabel = (receiver: { protocol: string; role: string; port: number }): string =>
  `${transportLabel(receiver.protocol)}/${receiver.role} :${receiver.port}`
