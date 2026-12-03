import { replaceEqualDeep, useQuery, type UseQueryResult } from '@tanstack/react-query'
import { z } from 'zod'
import { apiFetch } from '@/lib/api'
import { useConfig } from '@/lib/config-context'

// Contract with NCafe.Cashier.Domain.ReadModels.OrderStatus.
export const orderStatuses = ['Placed', 'Preparing', 'Completed', 'HandedOver'] as const
export type OrderStatus = (typeof orderStatuses)[number]

// Contract with NCafe.Cashier.Domain.ReadModels.PaymentStatus.
export const paymentStatuses = ['Unpaid', 'Declined', 'Paid'] as const
export type PaymentStatus = (typeof paymentStatuses)[number]

const ordersSchema = z.array(z.object({
  id: z.string(),
  version: z.number().int().nonnegative(),
  customerName: z.string(),
  items: z.array(z.object({ productId: z.string(), name: z.string(), quantity: z.number().int().positive() })),
  total: z.number(),
  status: z.enum(orderStatuses),
  payment: z.enum(paymentStatuses),
  paymentDeclineReason: z.string().nullable(),
}))
export type PlacedOrder = z.infer<typeof ordersSchema>[number]

/** What a pay request answered, kept until the list shows the order at this version or later. */
export type PaymentAnswer = { version: number; payment: 'Paid' | 'Declined'; declineReason: string | null }
export type OrdersData = { orders: PlacedOrder[]; answers: Readonly<Record<string, PaymentAnswer>> }
export const noOrders: OrdersData = { orders: [], answers: {} }

export const ordersKey = ['cashier', 'orders']
/** Barista's progress reaches Cashier through RabbitMQ and the projection, with no push to the screen. */
export const ordersRefreshInterval = 3_000

export function useOrders(): UseQueryResult<OrdersData> {
  const { cashierBaseAddress } = useConfig()
  return useQuery({
    queryKey: ordersKey,
    queryFn: async ({ signal }): Promise<OrdersData> => {
      const orders = ordersSchema.parse(await apiFetch<unknown>(cashierBaseAddress, '/orders', { signal }))
      return { orders, answers: {} }
    },
    refetchInterval: ordersRefreshInterval,
    retry: false,
    // Keep answers across station visits while the projection still lags.
    gcTime: Infinity,
    structuralSharing: (oldData, newData) =>
      replaceEqualDeep(oldData, mergeOrders(oldData as OrdersData | undefined, newData as OrdersData)),
  })
}

/** Both GETs and cache writes keep newer answers, even for orders the incoming list does not show. */
export function mergeOrders(current = noOrders, incoming: OrdersData): OrdersData {
  const answers = new Map(Object.entries(current.answers))
  for (const [id, answer] of Object.entries(incoming.answers)) {
    const previous = answers.get(id)
    if (!previous || answer.version > previous.version) answers.set(id, answer)
  }
  for (const { id, version } of incoming.orders) {
    const answer = answers.get(id)
    if (answer && version >= answer.version) answers.delete(id)
  }
  return { orders: incoming.orders, answers: Object.fromEntries(answers) }
}

export function recordPaymentAnswer(data: OrdersData, id: string, answer: PaymentAnswer): OrdersData {
  if (Object.hasOwn(data.answers, id) && data.answers[id].version >= answer.version) return data
  return { ...data, answers: { ...data.answers, [id]: answer } }
}

export function shownOrders(data: OrdersData | undefined): PlacedOrder[] {
  const { orders, answers } = data ?? noOrders
  return orders.map((order) => {
    const answer = answers[order.id]
    if (!Object.hasOwn(answers, order.id) || answer.version <= order.version) return order
    return { ...order, version: answer.version, payment: answer.payment, paymentDeclineReason: answer.declineReason }
  })
}
