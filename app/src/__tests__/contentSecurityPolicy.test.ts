// @vitest-environment node
import { describe, it, expect } from 'vitest'
import {
  CONTENT_SECURITY_POLICY,
  contentSecurityPolicy,
} from '../../scripts/lib/contentSecurityPolicy.mjs'

// The packaged page's Content-Security-Policy, and the Vite plugin that writes it into the built index.html.
// Whether the app actually runs under it is the smoke suite's question (security.spec.ts listens for violations
// across every workspace); what is pinned here is what the policy allows, written out rather than read back from
// the module, so loosening it takes a change to this file too.

const directives = Object.fromEntries(
  CONTENT_SECURITY_POLICY.split(';')
    .map((d) => d.trim())
    .filter(Boolean)
    .map((d) => {
      const [name, ...sources] = d.split(/\s+/)
      return [name!, sources.join(' ')]
    }),
)

describe('the policy', () => {
  it('runs only the app’s own scripts and styles — nothing inline, nothing evaluated', () => {
    expect(directives['default-src']).toBe("'self'")
    expect(directives['script-src']).toBe("'self'")
    expect(directives['style-src']).toBe("'self'")
    expect(CONTENT_SECURITY_POLICY).not.toContain('unsafe-inline')
    expect(CONTENT_SECURITY_POLICY).not.toContain('unsafe-eval')
  })

  it('connects only to the app’s own API, on loopback', () => {
    expect(directives['connect-src']).toBe("'self' http://127.0.0.1:* ws://127.0.0.1:*")
  })

  it('embeds, posts and rebases nothing', () => {
    expect(directives['object-src']).toBe("'none'")
    expect(directives['frame-src']).toBe("'none'")
    expect(directives['form-action']).toBe("'none'")
    expect(directives['base-uri']).toBe("'none'")
  })
})

describe('the Vite plugin', () => {
  const plugin = contentSecurityPolicy()

  it('applies to the build only: the dev server runs inline scripts of its own', () => {
    expect(plugin.apply).toBe('build')
  })

  it('writes the policy as the first thing in the head', () => {
    const html =
      '<!doctype html><html><head><meta charset="UTF-8" /><title>x</title></head><body></body></html>'
    const out = plugin.transformIndexHtml(html)

    expect(out).toContain(
      `<head><meta http-equiv="Content-Security-Policy" content="${CONTENT_SECURITY_POLICY}" />`,
    )
  })

  it('refuses a page with no head rather than shipping it unprotected', () => {
    expect(() => plugin.transformIndexHtml('<html><body></body></html>')).toThrow(/head/)
  })
})
