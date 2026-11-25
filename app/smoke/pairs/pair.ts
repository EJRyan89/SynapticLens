import { expect } from '@playwright/test'

/**
 * One partnered pair under test.
 *
 * SynapticLens's modules come in pairs — Simulator/Receiver over a socket, Generator/Validator over a message
 * set — and every flow is the same triple: a producer, a medium, a consumer. This type deliberately names none
 * of those media. That is what lets the next pair be a new *instance* rather than a new harness, and it is the
 * reason nothing below mentions a transport, a port, a workspace or a page.
 *
 * `CLAUDE.md`'s parity rule applies here exactly as it does to the product: anything not genuinely specific to
 * one direction belongs in shared machinery, or the suite drifts the same way the components would.
 */
export interface Pair {
  /** Used only in failure messages, so name it the way you would say it out loud. */
  readonly name: string

  /**
   * Set the producer going, and return the message identities it was handed.
   *
   * Returning them rather than taking them is what keeps this pair-agnostic: a Simulator is *given* a source and
   * reports its control ids, whereas a Generator *invents* them. Both can answer "what did you produce".
   */
  produce(): Promise<readonly string[]>

  /**
   * The identities the consumer has observed so far.
   *
   * Polled, so it must be cheap, side-effect free, and safe to call before anything has arrived.
   */
  observed(): Promise<readonly string[]>
}

/**
 * Assert that every identity the producer was given reaches the consumer, and nothing else does.
 *
 * "Identity survives the round trip" is the one oracle that works for every pair: generation assigns MSH-10
 * control ids, transmission preserves them, reception records them, validation reports against them, analysis
 * counts them. Equality rather than containment is deliberate — an extra id means state leaked in from
 * somewhere, which is a finding rather than a pass.
 *
 * Polled with a generous timeout and asserted as a **lower bound only**: that the messages eventually arrived,
 * never how quickly. Asserting elapsed time is what makes a suite like this flake, and a flaky suite gets
 * disabled and then catches nothing.
 */
export async function expectIdentitySurvives(pair: Pair): Promise<void> {
  const produced = [...(await pair.produce())].sort()

  await expect
    .poll(async () => [...(await pair.observed())].sort(), {
      message: `${pair.name}: the identities the producer sent did not all reach the consumer`,
      intervals: [250],
    })
    .toEqual(produced)
}
