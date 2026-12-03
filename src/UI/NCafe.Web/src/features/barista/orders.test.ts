import { expect, test } from 'vitest'
import { fromHubOrder, keepNewerVersions, upsertOrder, type BaristaOrder, type HubOrder } from './orders'

const ana: BaristaOrder = {
  id: 'ana-order',
  customerName: 'Ana',
  items: [{ name: 'Latte', quantity: 2 }],
  orderPlacedAt: '2026-12-02T00:00:00Z',
  version: 0,
  preparationStartedAt: null,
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

test('keeps the ticket with the higher version when an older copy of the same order arrives', () => {
  const started = { ...ana, version: 1, preparationStartedAt: '2026-12-02T00:05:00Z' }

  expect(upsertOrder([started], ana)).toEqual([started])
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
    preparationStartedAt: null,
  })
})

test('keeps the local copy of an order when its version is higher than the fetched one', () => {
  const started = { ...ana, version: 1, preparationStartedAt: '2026-12-02T00:05:00Z' }

  expect(keepNewerVersions([ana], [started])).toEqual([started])
})

test('takes the fetched copy of an order when its version is equal or higher', () => {
  const local = { ...ana, version: 1, preparationStartedAt: '2026-12-02T00:05:00.000Z' }
  const fetchedEqual = { ...ana, version: 1, preparationStartedAt: '2026-12-02T00:04:59.123Z' }
  const fetchedHigher = { ...ana, version: 2, preparationStartedAt: '2026-12-02T00:04:59.123Z' }

  expect(keepNewerVersions([fetchedEqual], [local])).toEqual([fetchedEqual])
  expect(keepNewerVersions([fetchedHigher], [local])).toEqual([fetchedHigher])
})

test('keeps orders only the fetch has and does not add orders only the local list has', () => {
  const ben = { ...ana, id: 'ben-order', orderPlacedAt: '2026-12-02T00:01:00Z' }
  const cleo = { ...ana, id: 'cleo-order', version: 3 }

  expect(keepNewerVersions([ben], [cleo])).toEqual([ben])
})
