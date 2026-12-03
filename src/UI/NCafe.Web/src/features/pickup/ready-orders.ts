import { QueryObserver, queryOptions, replaceEqualDeep, useQuery, type UseQueryResult } from '@tanstack/react-query'
import { z } from 'zod'
import { ordersRefreshInterval } from '@/features/cashier/orders'
import { apiFetch } from '@/lib/api'
import { useConfig } from '@/lib/config-context'

// GET /orders/ready returns every Completed order, oldest ready first.
export const readyOrdersSchema = z.array(z.object({
  id: z.string(),
  version: z.number().int().nonnegative(),
  customerName: z.string(),
  items: z.array(z.object({ name: z.string(), quantity: z.number().int().positive() })),
}))
export type ReadyOrder = z.infer<typeof readyOrdersSchema>[number]

export type PickupData = {
  orders: ReadyOrder[]
  /** Versions hidden after a successful or stale hand-over, while the projection still lists them. */
  movedPast: Readonly<Record<string, number>>
}
export const noPickup: PickupData = { orders: [], movedPast: {} }
// Cashier's ordersKey filters must never refetch or cancel this query.
export const readyOrdersKey = ['cashier', 'ready-orders']

export function useReadyOrders(): UseQueryResult<PickupData> {
  const { cashierBaseAddress } = useConfig()
  const options = queryOptions({
    queryKey: readyOrdersKey,
    queryFn: async ({ client, signal }): Promise<PickupData> => {
      // Query cancels a signal-aware GET when its last observer leaves. Keep it observed until it settles,
      // so a route change cannot cancel or overlap it and every stored list is processed in send order.
      const observer = new QueryObserver(client, { ...options, enabled: false })
      const unsubscribe = observer.subscribe(({ fetchStatus }) => {
        if (fetchStatus === 'idle') queueMicrotask(unsubscribe)
      })
      const orders = readyOrdersSchema.parse(await apiFetch<unknown>(cashierBaseAddress, '/orders/ready', { signal }))
      return { orders, movedPast: {} }
    },
    refetchInterval: ordersRefreshInterval,
    retry: false,
    // Closing the board must preserve the versions that still hide orders in a lagging projection.
    gcTime: Infinity,
    structuralSharing: (oldData, newData) =>
      replaceEqualDeep(oldData, mergePickup(oldData as PickupData | undefined, newData as PickupData)),
  })
  return useQuery(options)
}

/** For both GET results and setQueryData writes. An absent or newer order retires its entry. */
export function mergePickup(current = noPickup, incoming: PickupData): PickupData {
  const entries = new Map(Object.entries(current.movedPast))
  for (const [id, version] of Object.entries(incoming.movedPast)) {
    entries.set(id, Math.max(entries.get(id) ?? -1, version))
  }

  const hiding: [string, number][] = []
  for (const { id, version } of incoming.orders) {
    const movedPast = entries.get(id)
    if (movedPast !== undefined && version <= movedPast) hiding.push([id, movedPast])
  }
  return { orders: incoming.orders, movedPast: Object.fromEntries(hiding) }
}

export function recordMovedPast(data: PickupData, { id, version }: ReadyOrder): PickupData {
  if (Object.hasOwn(data.movedPast, id) && data.movedPast[id] >= version) return data
  return { ...data, movedPast: { ...data.movedPast, [id]: version } }
}

export function awaitingPickup(data: PickupData | undefined): ReadyOrder[] {
  const { orders, movedPast } = data ?? noPickup
  return orders.filter(({ id, version }) => !(Object.hasOwn(movedPast, id) && version <= movedPast[id]))
}
