import { defineConfig } from '@playwright/test'

export default defineConfig({
  testDir: 'pairs',
  testMatch: '**/*.spec.ts',

  // Safe in parallel only because `fixtures/certificateLock.ts` serialises every mutation of
  // `Cert:\CurrentUser\My`. A per-worker certificate subject does not, and assuming it did is what broke the
  // previous attempt at this. Raising the count is a measurement, not an edit — each test launches a packaged
  // Electron app with its own API process.
  fullyParallel: true,
  // A fixed count rather than Playwright's share-of-cores default: a share resolves differently on every host,
  // so the count measured on a workstation would not be the count a runner uses.
  workers: 2,

  // No retries. A retry turns "flaky" into "green", which trains the reader to ignore red. If a flow is
  // unreliable, that is the finding.
  retries: 0,

  forbidOnly: !!process.env.CI,

  // Bounds on patience, never assertions: nothing here asserts how *long* something took, only that it
  // eventually happened.
  timeout: 180_000,
  expect: { timeout: 60_000 },

  reporter: [['list']],
})
