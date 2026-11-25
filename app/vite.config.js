import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { contentSecurityPolicy } from './scripts/lib/contentSecurityPolicy.mjs'

// base './' so the production build loads correctly from file:// inside Electron. The Content-Security-Policy is
// written into the built page only — scripts/lib/contentSecurityPolicy.mjs has why.
export default defineConfig({
  base: './',
  plugins: [react(), tailwindcss(), contentSecurityPolicy()],
  build: {
    outDir: 'dist',
    rollupOptions: {
      // `i18next-pseudo` ships without a `sideEffects: false` hint, so Rollup keeps it even though the only
      // `new Pseudo(...)` sits behind a statically-false `import.meta.env.DEV` branch in production. Marking
      // it side-effect-free lets that dead branch drop the library entirely, so the dev-only pseudo-locale is
      // physically absent from the packaged app (same principle as `MapOpenApi` being compiled out of Release).
      treeshake: { moduleSideEffects: (id) => !id.includes('i18next-pseudo') },
    },
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: './src/test/setup.ts',
    // The renderer's unit tests, plus the handful of `smoke/` modules that are unit-testable on their own.
    // Vitest's default glob matches `*.spec.ts` anywhere, so without an explicit `include` it collects the
    // Playwright flows and they fail with "Playwright Test did not expect test() to be called here". Two
    // runners, two globs — and the second pattern is written so the two cannot overlap by construction:
    // Playwright's `testMatch` is `**/*.spec.ts`, which `.unit.test.ts` cannot match, so a smoke module can
    // carry a unit test without either runner reaching for the other's files.
    //
    // Only `smoke/fixtures/` code with no Playwright and no packaged app in it qualifies — `certificateLock`
    // is the case this was added for. A flow belongs in the Playwright suite; the bar there is a defect a unit
    // test over the same code could not see.
    include: ['src/**/*.{test,spec}.{ts,tsx}', 'smoke/**/*.unit.test.ts'],
    // Vitest's 5s default is calibrated for a warm module cache, and this suite's gate never has one:
    // `check.ps1`'s frontend group runs `npm ci` immediately before it, by design, so `node_modules` is freshly
    // written and nothing is in the OS file cache while 44 files compete for it. The cold path inflates a test
    // several-fold to an order of magnitude, which made the default a coin toss for anything doing real setup,
    // and cost intermittent gate failures on changes that never touched the renderer.
    //
    // 15s is a calibration, not a licence: it is generous headroom over a typical test, while a genuine hang
    // still fails in seconds rather than minutes. Raise a *specific* test above
    // this only with a measured reason, as `eslintI18nRule.test.ts` does.
    testTimeout: 15_000,
    // **These four numbers are the whole coverage policy, and they live only here.** Documented elsewhere as
    // "coverage gates"; the figures are deliberately not repeated in CLAUDE.md, CONTRIBUTING.md or the
    // guidelines, so changing them stays a one-line edit rather than a five-file one that drifts.
    //
    // Set about two points under the measured figures rather than at them (lines 84.04, statements 82.78,
    // branches 80.04, functions 74.65 on 2026-08-16). At-the-line thresholds fail on any refactor that moves a
    // branch, and a gate that fails for no defect is one people learn to tune down — which is the objection the
    // previous no-threshold comment here was making, and it is answered by headroom rather than by absence.
    //
    // The figure understates true coverage: source reached only by the smoke suite reads as uncovered, since
    // that suite drives the packaged app with no v8 instrumentation, and a mocked module reads as untested. So
    // this is a floor under a pessimistic measure, which is the safe direction for a gate.
    //
    // The backend collects coverage in its own gating group but is **not** gated on a number, and that is a
    // measurement gap rather than a policy one: `--collect:"XPlat Code Coverage"` writes one report per test
    // project, each covering every assembly that project loaded, so the nine reports double-count shared
    // assemblies and there is no single figure to gate on until they are merged.
    coverage: {
      provider: 'v8',
      reporter: ['text-summary', 'html', 'cobertura'],
      reportsDirectory: './coverage',
      include: ['src/**/*.{ts,tsx}'],
      // Generated (schema.d.ts), type-only (*.d.ts), the Vite entry point, and the test harness itself. None of
      // them have branches worth counting, and leaving them in drags the figure around for no signal.
      exclude: ['src/api/schema.d.ts', 'src/**/*.d.ts', 'src/main.tsx', 'src/test/**'],
      thresholds: {
        lines: 82,
        statements: 80,
        branches: 78,
        functions: 72,
      },
    },
  },
})
