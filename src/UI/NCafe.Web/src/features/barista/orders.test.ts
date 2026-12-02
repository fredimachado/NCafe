import { expect, test } from 'vitest'
import { fromHubOrder, upsertOrder, type BaristaOrder, type HubOrder } from './orders'

const ana: BaristaOrder = {
  id: 'ana-order',
  customerName: 'Ana',
  items: [{ name: 'Latte', quantity: 2 }],
  orderPlacedAt: '2026-12-02T00:00:00Z',
  version: 0,
}

const hubAna: HubOrder = {
  id: ana.id,
  customer: 'Ana',
  orderItems: [{ name: 'Flat white', quantity: 1 }],
  orderPlacedAt: ana.orderPlacedAt,
  version: 2,
}

test('replaces the GET order when the same id arrives through the hub', () => {
  const fromHub = fromHubOrder(hubAna)

  expect(upsertOrder([ana], fromHub)).toEqual([fromHub])
})

test('sorts oldest first when the newer order was inserted first', () => {
  const ben = { ...ana, id: 'ben-order', orderPlacedAt: '2026-12-02T00:01:00Z' }

  expect(upsertOrder(upsertOrder([], ben), ana)).toEqual([ana, ben])
})

test('maps the hub customer and items to the barista order', () => {
  expect(fromHubOrder(hubAna)).toEqual({
    id: hubAna.id,
    customerName: hubAna.customer,
    items: hubAna.orderItems,
    orderPlacedAt: hubAna.orderPlacedAt,
    version: hubAna.version,
  })
})
