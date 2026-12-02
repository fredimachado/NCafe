import { expect, test } from 'vitest'
import { createSerialQueue } from './serial-queue'

function deferred() {
  let resolve!: () => void
  let reject!: (reason: Error) => void
  const promise = new Promise<void>((res, rej) => { resolve = res; reject = rej })
  return { promise, resolve, reject }
}

test('runs the second task only after the first one settles', async () => {
  const enqueue = createSerialQueue()
  const a = deferred()
  const log: string[] = []

  const first = enqueue(async () => { log.push('A started'); await a.promise; log.push('A done') })
  const second = enqueue(async () => { log.push('B started'); log.push('B done') })

  await Promise.resolve()
  expect(log).toEqual(['A started'])

  a.resolve()
  await Promise.all([first, second])
  expect(log).toEqual(['A started', 'A done', 'B started', 'B done'])
})

test('a rejected task does not block the next one', async () => {
  const enqueue = createSerialQueue()
  const a = deferred()

  const first = enqueue(() => a.promise)
  const second = enqueue(async () => 'B ran')
  a.reject(new Error('A failed'))

  await expect(first).rejects.toThrow('A failed')
  await expect(second).resolves.toBe('B ran')
})
