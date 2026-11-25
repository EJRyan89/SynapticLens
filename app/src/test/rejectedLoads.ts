/**
 * Three ways a load fails, which a flag alone renders as one sentence: a backend that is not there, one that
 * answered and said why, and one that answered without saying. A component that keeps the cause names each
 * differently, and a suite ranges over these to show it does.
 *
 * The expected sentences are written out rather than read from the catalogue: a test that took them from the
 * code under test would pass whatever the code said.
 */
export const REJECTED_LOADS = {
  unreachable: {
    cause: { isAxiosError: true, code: 'ERR_NETWORK', message: 'Network Error' },
    says: 'The SynapticLens service is not answering.',
  },
  answeredWithReason: {
    cause: {
      isAxiosError: true,
      message: 'Request failed with status code 500',
      response: {
        status: 500,
        data: { status: 500, detail: 'The store is locked by another process.' },
      },
    },
    says: 'The store is locked by another process.',
  },
  // An unexpected 500 carries a problem body with no `detail`, so the component's own sentence is all there is.
  answeredWithoutReason: {
    cause: {
      isAxiosError: true,
      message: 'Request failed with status code 500',
      response: { status: 500, data: { status: 500, title: 'Internal Server Error' } },
    },
  },
} as const
