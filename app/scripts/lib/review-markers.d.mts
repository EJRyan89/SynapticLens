// Ambient types for the plain-ESM dev-script helper (review-markers.mjs), so its Vitest test type-checks without
// `allowJs` — the same arrangement as todo-refs.d.mts. The helper stays plain `.mjs` because
// `scripts/check-doc-refs.mjs` runs it under node directly, with no build step.

/** Every line of one document that carries a review date, as `path:line: …` failures. */
export declare function findReviewMarkers(file: string, text: string): string[]
