/** Runs tasks strictly one after another, in the order they were enqueued. A rejected task does not block later ones. */
export function createSerialQueue() {
  let tail: Promise<unknown> = Promise.resolve()

  return function enqueue<T>(task: () => Promise<T>): Promise<T> {
    const run = tail.then(task)
    tail = run.catch(() => undefined)
    return run
  }
}
