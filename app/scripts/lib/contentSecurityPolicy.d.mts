// Ambient types for the plain-ESM Content-Security-Policy module (contentSecurityPolicy.mjs), so its Vitest test
// type-checks without `allowJs`. It stays plain `.mjs` because vite.config.js imports it directly.

/** The packaged page's policy, as the meta element carries it. */
export declare const CONTENT_SECURITY_POLICY: string

/** The Vite plugin writing it into the built index.html. */
export declare function contentSecurityPolicy(): {
    name: string
    apply: 'build'
    transformIndexHtml(html: string): string
}
