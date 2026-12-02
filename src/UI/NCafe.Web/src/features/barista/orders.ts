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
  }
}

export function upsertOrder(list: BaristaOrder[], order: BaristaOrder): BaristaOrder[] {
return [...removeOrder(list, order.id), order].sort(
    (a, b) => Date.parse(a.orderPlacedAt) - Date.parse(b.orderPlacedAt),
  )
}

export function removeOrder(list: BaristaOrder[], id: string): BaristaOrder[] {
  return list.filter((order) => order.id !== id)
}
