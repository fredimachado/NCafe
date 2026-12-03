import type { QueryClient } from '@tanstack/react-query'
import { z } from 'zod'
import { apiFetch } from '@/lib/api'
import { noOrders, ordersKey, recordAnswer, type OrdersData, type PlacedOrder } from './orders'

export const remakeKey = ['cashier', 'remake']
export const remakeOutcomeSchema = z.object({
  version: z.number().int().nonnegative(),
  remake: z.number().int().positive(),
})
export type RemakableOrder = Pick<PlacedOrder, 'id' | 'version' | 'customerName' | 'status'>

export async function writeRemake(baseAddress: string, { id, version }: RemakableOrder) {
  return remakeOutcomeSchema.parse(await apiFetch<unknown>(baseAddress, '/orders/remake', {
    body: { orderId: id, version },
  }))
}

/** A remake puts the order back to Placed at the returned version; its payment does not change. */
export function recordRemakeOutcome(queryClient: QueryClient, id: string, { version, remake }: z.infer<typeof remakeOutcomeSchema>): void {
  queryClient.setQueryData<OrdersData>(
    ordersKey,
    (data = noOrders) => recordAnswer(data, id, { changes: {
      status: { value: 'Placed', version },
      remake: { value: remake, version },
    } }),
    { updatedAt: queryClient.getQueryState(ordersKey)?.dataUpdatedAt },
  )
}
