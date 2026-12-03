import { z } from 'zod'

const orderIdentity = z.object({
  id: z.string(),
  orderPlacedAt: z.iso.datetime({ offset: true }),
  version: z.number().int().nonnegative(),
})
const items = z.array(z.object({ name: z.string(), quantity: z.number() }))

export const ordersSchema = z.array(orderIdentity.extend({
  customerName: z.string(),
  items,
  preparationStartedAt: z.iso.datetime({ offset: true }).nullable(),
}))
export type BaristaOrder = z.infer<typeof ordersSchema>[number]

export const hubOrderSchema = orderIdentity.extend({
  customer: z.string(),
  orderItems: items,
})
export type HubOrder = z.infer<typeof hubOrderSchema>

export function fromHubOrder(order: HubOrder): BaristaOrder {
  return {
    id: order.id,
    customerName: order.customer,
    items: order.orderItems,
    orderPlacedAt: order.orderPlacedAt,
    version: order.version,
    // The hub announces new orders only, and a new order is never started.
    preparationStartedAt: null,
  }
}

export const startedSchema = z.object({ version: z.number().int().nonnegative() })

// A GET can read Barista's projection before it applied a write this screen already saw confirmed (a Start). Per
// ticket, keep the local copy when its version is higher; otherwise take the fetched copy, which carries the server's
// start time. Fetched-only orders are kept; nothing is added from `current`.
export function keepNewerVersions(fetched: BaristaOrder[], current: BaristaOrder[]): BaristaOrder[] {
  const local = new Map(current.map((order) => [order.id, order]))
  return fetched.map((order) => {
    const mine = local.get(order.id)
    return mine && mine.version > order.version ? mine : order
  })
}

// A hub announcement or an in-flight change can be older than the copy we hold, so the
// higher version wins: a late placement must not turn a started ticket back into a new one.
export function upsertOrder(list: BaristaOrder[], order: BaristaOrder): BaristaOrder[] {
  const current = list.find((o) => o.id === order.id)
  if (current && current.version > order.version) return list
  return [...removeOrder(list, order.id), order].sort(
    (a, b) => Date.parse(a.orderPlacedAt) - Date.parse(b.orderPlacedAt),
  )
}

export function removeOrder(list: BaristaOrder[], id: string): BaristaOrder[] {
  return list.filter((order) => order.id !== id)
}
