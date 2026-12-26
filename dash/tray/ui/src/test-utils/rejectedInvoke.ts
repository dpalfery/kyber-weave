/**
 * Preserve a real rejected promise for the component while consuming the
 * unhandled chain created by the pre-fix `void promise.then(...)` code.
 */
export function rejectedInvoke<T>(error: Error): Promise<T> {
  const promise = Promise.reject<T>(error)
  const originalThen = promise.then.bind(promise)
  void originalThen(undefined, () => undefined)
  promise.then = ((onFulfilled, onRejected) => {
    const chained = originalThen(onFulfilled, onRejected)
    void chained.catch(() => undefined)
    return chained
  }) as typeof promise.then
  return promise
}
