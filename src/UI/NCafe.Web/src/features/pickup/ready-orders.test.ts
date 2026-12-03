import { QueryClient, replaceEqualDeep } from '@tanstack/react-query'
import { expect, test } from 'vitest'
import { awaitingPickup, mergePickup, noPickup, readyOrdersKey, recordMovedPast, type PickupData, type ReadyOrder } from './ready-orders'

const ana: ReadyOrder = { id: 'order-1', version: 5, customerName: 'Ana', items: [{ name: 'Latte', quantity: 2 }] }
const current: PickupData = { orders: [ana], movedPast: { [ana.id]: ana.version } }

test('an entry hides its order at that version or lower and not at a newer one', () => {
  const older = { ...ana, version: 4 }
  const newer = { ...ana, version: 6 }
  expect(awaitingPickup(current)).toEqual([])
  expect(awaitingPickup({ ...current, orders: [older] })).toEqual([])
  expect(awaitingPickup({ ...current, orders: [newer] })).toEqual([newer])
})

test('a list without the order retires its entry', () => {
  expect(mergePickup(current, noPickup).movedPast).toEqual({})
})

test('a list with a newer version retires its entry', () => {
  const newer = { ...ana, version: 6 }
  expect(mergePickup(current, { ...noPickup, orders: [newer] }).movedPast).toEqual({})
})

test('a GET result keeps the cached entries', () => {
  const incoming = { ...noPickup, orders: [{ ...ana }] }
  expect(mergePickup(current, incoming).movedPast).toEqual(current.movedPast)
  expect(replaceEqualDeep(current, mergePickup(current, incoming)).movedPast).toBe(current.movedPast)
})

test('recording keeps the higher version', () => {
  const client = new QueryClient()
  client.setQueryData(readyOrdersKey, { ...noPickup, orders: [ana] })
  client.setQueryData<PickupData>(readyOrdersKey, (data = noPickup) => recordMovedPast(data, ana))
  client.setQueryData<PickupData>(readyOrdersKey, (data = noPickup) => recordMovedPast(data, { ...ana, version: 4 }))

  expect(client.getQueryData<PickupData>(readyOrdersKey)?.movedPast).toEqual({ [ana.id]: 5 })
  client.clear()
})
