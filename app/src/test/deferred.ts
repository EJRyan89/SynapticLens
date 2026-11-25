/**
 * A promise settled from outside, so a test decides the order two requests come back in.
 *
 * `Promise.withResolvers` does the same and is ES2024, past the `lib` this tree compiles against.
 */
export function deferred<T>() {
  let resolve!: (value: T) => void
  let reject!: (reason: unknown) => void
  const promise = new Promise<T>((res, rej) => {
    resolve = res
    reject = rej
  })
  return { promise, resolve, reject }
}
