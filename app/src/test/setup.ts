import '@testing-library/jest-dom/vitest' // registers jest-dom matchers on vitest's expect (+ types)
import '../i18n/index.js' // initialize i18next so useTranslation returns English in component tests

// jsdom has no ResizeObserver; components that measure layout (e.g. react-resizable-panels) need one.
class ResizeObserverStub {
  observe() {}
  unobserve() {}
  disconnect() {}
}
globalThis.ResizeObserver ??= ResizeObserverStub as unknown as typeof ResizeObserver
