import { expect, test } from 'vitest'
import { canCancel, canRemake, canTakePayment, mergeOrders, recordAnswer, refundDue, shownOrders, type OrderAnswer, type OrdersData, type PlacedOrder } from './orders'

const ana: PlacedOrder = {
  id: 'ana',
  version: 4,
  customerName: 'Ana',
  items: [{ productId: 'latte', name: 'Latte', quantity: 1 }],
  total: 4.9,
  status: 'Placed',
  payment: 'Unpaid',
  paymentDeclineReason: null,
  refundFailureReason: null,
  remake: 0,
}
const ben: PlacedOrder = { ...ana, id: 'ben', customerName: 'Ben' }
const paid: OrderAnswer = {
  changes: { payment: { value: 'Paid', version: 5 }, paymentDeclineReason: { value: null, version: 5 } },
}
const declined: OrderAnswer = {
  changes: { payment: { value: 'Declined', version: 5 }, paymentDeclineReason: { value: 'Test card declined', version: 5 } },
}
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
  const older: OrdersData = { orders: [ana], answers: { ana: {
    changes: { payment: { value: 'Declined', version: 4 }, paymentDeclineReason: { value: 'Test card declined', version: 4 } },
  } } }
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
    { ...ana, version: 5, payment: 'Declined', paymentDeclineReason: 'Test card declined' },
    newerBen,
  ])
  expect(shownOrders(undefined)).toEqual([])
})

test('canTakePayment, canCancel and refundDue follow status and payment', () => {
  const cases = [
    { status: 'Placed', payments: ['Unpaid', 'Declined'], take: true, cancel: true, refund: false },
    { status: 'Placed', payments: ['Paid', 'Refunded', 'RefundFailed'], take: false, cancel: true, refund: false },
    { status: 'Preparing', payments: ['Unpaid', 'Declined'], take: true, cancel: true, refund: false },
    { status: 'Preparing', payments: ['Paid', 'Refunded', 'RefundFailed'], take: false, cancel: true, refund: false },
    { status: 'Completed', payments: ['Unpaid', 'Declined'], take: true, cancel: true, refund: false },
    { status: 'Completed', payments: ['Paid', 'Refunded', 'RefundFailed'], take: false, cancel: true, refund: false },
    { status: 'HandedOver', payments: ['Unpaid', 'Declined'], take: true, cancel: false, refund: false },
    { status: 'HandedOver', payments: ['Paid', 'Refunded', 'RefundFailed'], take: false, cancel: false, refund: false },
    { status: 'Canceled', payments: ['Unpaid', 'Declined', 'Refunded'], take: false, cancel: false, refund: false },
    { status: 'Canceled', payments: ['Paid', 'RefundFailed'], take: false, cancel: false, refund: true },
  ] satisfies { status: PlacedOrder['status']; payments: PlacedOrder['payment'][]; take: boolean; cancel: boolean; refund: boolean }[]
  for (const { status, payments, take, cancel, refund } of cases) {
    for (const payment of payments) {
      const order = { ...ana, status, payment }
      expect([canTakePayment(order), canCancel(order), refundDue(order)], `${status}/${payment}`).toEqual([take, cancel, refund])
    }
  }
})

test('canRemake follows status', () => {
  const remakable: Record<PlacedOrder['status'], boolean> = {
    Placed: false, Preparing: false, Completed: true, HandedOver: true, Canceled: false,
  }
  for (const [status, expected] of Object.entries(remakable) as [PlacedOrder['status'], boolean][]) {
    expect(canRemake({ ...ana, status, payment: 'Paid' }), status).toBe(expected)
  }
})

test('an older answer arriving after a newer one keeps the fields the newer one did not set', () => {
  const stale: OrdersData = { orders: [ana], answers: {} }
  const cancel: OrderAnswer = { changes: {
    status: { value: 'Canceled', version: 5 },
    payment: { value: 'Unpaid', version: 5 },
    refundFailureReason: { value: null, version: 5 },
  } }
  const pay: OrderAnswer = { changes: {
    payment: { value: 'Paid', version: 6 },
    paymentDeclineReason: { value: null, version: 6 },
  } }
  for (const [first, second] of [[cancel, pay], [pay, cancel]]) {
    const recorded = recordAnswer(recordAnswer(stale, ana.id, first), ana.id, second)
    const merged = mergeOrders({ ...stale, answers: { ana: first } }, { ...stale, answers: { ana: second } })
    for (const data of [recorded, merged]) {
      const [row] = shownOrders(data)
      expect(row).toMatchObject({ version: 6, status: 'Canceled', payment: 'Paid' })
      expect(refundDue(row)).toBe(true)
      expect(canCancel(row)).toBe(false)
      expect(canTakePayment(row)).toBe(false)
    }
  }
})

test('holds the newest value of every field in every order of pay, cancel and refund answers and two list refreshes', () => {
  type Event = { version: number; values: Partial<PlacedOrder>; apply: (data: OrdersData) => OrdersData }
  const fetch = (row: PlacedOrder): Event => ({
    version: row.version, values: row, apply: (data) => mergeOrders(data, { orders: [row], answers: {} }),
  })
  const answer = (version: number, values: Partial<PlacedOrder>, change: OrderAnswer): Event => ({
    version, values, apply: (data) => recordAnswer(data, ana.id, change),
  })
  const stale = fetch(ana)
  const settled = fetch({ ...ana, version: 7, status: 'Canceled', payment: 'Refunded' })
  const pay = answer(5, { payment: 'Paid' }, { changes: { payment: { value: 'Paid', version: 5 } } })
  const failed = { status: 'Canceled', payment: 'RefundFailed', refundFailureReason: 'Test refund failed' } as const
  const cancel = answer(6, failed, { changes: {
    status: { value: failed.status, version: 6 },
    payment: { value: failed.payment, version: 6 },
    refundFailureReason: { value: failed.refundFailureReason, version: 6 },
  } })
  const refund = answer(7, { payment: 'Refunded', refundFailureReason: null }, { changes: {
    payment: { value: 'Refunded', version: 7 },
    refundFailureReason: { value: null, version: 7 },
  } })
  const older = answer(7, { paymentDeclineReason: 'Old decline' }, {
    changes: { paymentDeclineReason: { value: 'Old decline', version: 7 } },
  })
  const cleared = fetch({ ...ana, version: 10, status: 'Canceled', payment: 'Paid' })
  const newer = answer(12, { payment: 'Refunded', refundFailureReason: null }, { changes: {
    payment: { value: 'Refunded', version: 12 },
    refundFailureReason: { value: null, version: 12 },
  } })

  for (const events of [
    ...permutations([pay, cancel, refund, stale, settled]).filter((steps) => steps.indexOf(stale) < steps.indexOf(settled)),
    ...permutations([older, newer, stale, cleared]).filter((steps) => steps.indexOf(stale) < steps.indexOf(cleared)),
  ]) {
    let data: OrdersData = { orders: [ana], answers: {} }
    const seen: Event[] = [stale]
    for (const event of events) {
      data = event.apply(data)
      seen.push(event)
      const byVersion = seen.toSorted((a, b) => a.version - b.version)
      const expected = Object.assign({}, ...byVersion.map(({ version, values }) => ({ ...values, version })))
      expect(shownOrders(data), seen.map(({ version }) => version).join(' → ')).toEqual([expected])
    }
  }
})

function permutations<T>(items: T[]): T[][] {
  if (items.length <= 1) return [items]
  return items.flatMap((item, index) =>
    permutations([...items.slice(0, index), ...items.slice(index + 1)]).map((rest) => [item, ...rest]))
}
