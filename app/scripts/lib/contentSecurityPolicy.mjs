// The packaged page's Content-Security-Policy, and the Vite plugin that writes it into the built index.html.
//
// **Defence in depth behind the navigation lock** (electron/windowSecurity.cjs): the renderer displays bytes that
// arrive from network peers, and React escapes all of them, but a policy is what makes "nothing on this page runs
// that the build did not put there" a property of the page rather than of every component written since. Script
// and style come from the bundle only; the one connection out is the app's own API on loopback.
//
// `style-src 'self'` holds without 'unsafe-inline' because every inline style in the app is set through CSSOM —
// React's `style` prop, react-resizable-panels, the custom-theme overrides — which a policy does not restrict. A
// `style` attribute written into markup, or a `<style>` element, would be refused. security.spec.ts proves it by
// listening for violations across every workspace.
//
// **Build only.** Vite's dev server serves inline scripts and opens a websocket of its own for module reloading;
// a policy there would need 'unsafe-inline', weakening exactly the claim this one makes, and the packaged app is
// what users run and what the smoke suite drives.

export const CONTENT_SECURITY_POLICY = [
  "default-src 'self'",
  "script-src 'self'",
  "style-src 'self'",
  "img-src 'self' data:",
  "connect-src 'self' http://127.0.0.1:* ws://127.0.0.1:*",
  "object-src 'none'",
  "frame-src 'none'",
  "form-action 'none'",
  "base-uri 'none'",
].join('; ')

/** A Vite plugin writing the policy as the first element of the built page's head. */
export function contentSecurityPolicy() {
  return {
    name: 'synapticlens-content-security-policy',
    apply: 'build',
    transformIndexHtml(html) {
      if (!html.includes('<head>')) {
        // A page with nowhere to put the policy would ship without one, silently — refuse the build instead.
        throw new Error(
          'index.html has no <head>, so the Content-Security-Policy cannot be written into it.',
        )
      }
      return html.replace(
        '<head>',
        `<head><meta http-equiv="Content-Security-Policy" content="${CONTENT_SECURITY_POLICY}" />`,
      )
    },
  }
}
