import { useQuery, type UseQueryResult } from '@tanstack/react-query'
import { z } from 'zod'
import { apiFetch } from '@/lib/api'
import { useConfig } from '@/lib/config-context'

// Contract with NCafe.Cashier.Domain.ReadModels.OrderStatus.
export const orderStatuses = ['Placed', 'Preparing', 'Completed', 'HandedOver'] as const
export type OrderStatus = (typeof orderStatuses)[number]

const ordersSchema = z.array(z.object({
  id: z.string(),
  customerName: z.string(),
  items: z.array(z.object({ productId: z.string(), name: z.string(), quantity: z.number().int().positive() })),
  total: z.number(),
  status: z.enum(orderStatuses),
}))
export type PlacedOrder = z.infer<typeof ordersSchema>[number]

export const ordersKey = ['cashier', 'orders']
/** Barista's progress reaches Cashier through RabbitMQ and the projection, with no push to the screen. */
export const ordersRefreshInterval = 3_000

export function useOrders(): UseQueryResult<PlacedOrder[]> {
  const { cashierBaseAddress } = useConfig()
  return useQuery({
    queryKey: ordersKey,
    queryFn: async ({ signal }) => ordersSchema.parse(await apiFetch<unknown>(cashierBaseAddress, '/orders', { signal })),
    refetchInterval: ordersRefreshInterval,
    retry: false,
  })
}
