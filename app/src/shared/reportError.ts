/**
 * Report a failure that has no user-visible home.
 *
 * Components surface their own errors through local `error` state rendered as `text-err`; this is for the layer
 * beneath that — settings persistence, session restore, i18n init, SignalR subscriptions — where there is no
 * component and no place to put a message. Before this existed those rejections were simply dropped, which is
 * how a failed SignalR subscription and a failed i18n init both became silent.
 *
 * A failure that does have a home can come here as well, when the sentence rendered there condenses it: a load
 * that fails says why in its own place, and the console keeps the status and the stack that sentence leaves out.
 *
 * One function rather than scattered `console.error` calls so there is a single place to change when this should
 * become a toast, a log file, or telemetry. Deliberately not thrown: a failed background save must not take the
 * UI down with it.
 */
export function reportError(context: string, error: unknown): void {
  // The renderer console is the only sink available today. No lint suppression is needed: `no-console` is not enabled,
  // and an unused disable directive is itself a lint error.
  console.error(`[SynapticLens] ${context}:`, error)
}
