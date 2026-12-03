import { expect, test } from 'vitest'
import { mergeOrders, shownOrders, type OrdersData, type PaymentAnswer, type PlacedOrder } from './orders'

const ana: PlacedOrder = {
  id: 'ana',
  version: 4,
  customerName: 'Ana',
  items: [{ productId: 'latte', name: 'Latte', quantity: 1 }],
  total: 4.9,
  status: 'Placed',
  payment: 'Unpaid',
  paymentDeclineReason: null,
}
const ben: PlacedOrder = { ...ana, id: 'ben', customerName: 'Ben' }
const paid: PaymentAnswer = { version: 5, payment: 'Paid', declineReason: null }
const declined: PaymentAnswer = { version: 5, payment: 'Declined', declineReason: 'Test card declined' }
const current: OrdersData = { orders: [ana], answers: { ana: paid } }

test('mergeOrders keeps an answer whose order is absent from the incoming list', () => {
  expect(mergeOrders(current, { orders: [], answers: {} }).answers).toEqual({ ana: paid })
})

test('mergeOrders keeps an answer while its listed row has a lower version', () => {
  expect(mergeOrders(current, { orders: [ana], answers: {} }).answers).toEqual({ ana: paid })
})

test.each([5, 6])('mergeOrders retires an answer when its listed row reaches version %i', (version) => {
  expect(mergeOrders(current, { orders: [{ ...ana, version, payment: 'Paid' }], answers: {} }).answers).toEqual({})
})

test('mergeOrders keeps the higher version when two answers for one order meet', () => {
  const older = { orders: [ana], answers: { ana: { ...declined, version: 4 } } }
  expect(mergeOrders(current, older).answers).toEqual({ ana: paid })
  expect(mergeOrders(older, current).answers).toEqual({ ana: paid })
})

test('mergeOrders takes membership from the incoming list', () => {
  expect(mergeOrders(current, { orders: [ben], answers: {} }).orders).toEqual([ben])
})

test('shownOrders overlays only listed rows with a newer answer', () => {
  const newerBen: PlacedOrder = { ...ben, version: 6, payment: 'Paid' }
  const data = { orders: [ana, newerBen], answers: { ana: declined, ben: declined, cy: paid } }

  expect(shownOrders(data)).toEqual([
    { ...ana, version: 5, payment: 'Declined', paymentDeclineReason: declined.declineReason },
    newerBen,
  ])
  expect(shownOrders(undefined)).toEqual([])
})
