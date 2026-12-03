import { replaceEqualDeep, useQuery, type UseQueryResult } from '@tanstack/react-query'
import { z } from 'zod'
import { apiFetch } from '@/lib/api'
import { useConfig } from '@/lib/config-context'

// Contract with NCafe.Cashier.Domain.ReadModels.OrderStatus.
export const orderStatuses = ['Placed', 'Preparing', 'Completed', 'HandedOver', 'Canceled'] as const
export type OrderStatus = (typeof orderStatuses)[number]

// Contract with NCafe.Cashier.Domain.ReadModels.PaymentStatus.
export const paymentStatuses = ['Unpaid', 'Declined', 'Paid', 'RefundFailed', 'Refunded'] as const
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
  refundFailureReason: z.string().nullable(),
  remake: z.number().int().nonnegative(),
}))
export type PlacedOrder = z.infer<typeof ordersSchema>[number]

const answerFields = ['status', 'payment', 'paymentDeclineReason', 'refundFailureReason', 'remake'] as const
type AnswerField = (typeof answerFields)[number]
export type AnswerChanges = Partial<Pick<PlacedOrder, AnswerField>>

/** Keep each write's field until the fetched row reaches the version that set it. */
export type OrderAnswer = {
  changes: { [Field in AnswerField]?: { value: PlacedOrder[Field]; version: number } }
}
export type OrdersData = { orders: PlacedOrder[]; answers: Readonly<Record<string, OrderAnswer>> }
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
    answers.set(id, previous ? mergeAnswer(previous, answer) : answer)
  }
  for (const { id, version } of incoming.orders) {
    const answer = answers.get(id)
    if (!answer) continue
    const changes = { ...answer.changes }
    for (const field of answerFields) {
      const change = changes[field]
      if (change && change.version <= version) delete changes[field]
    }
    if (Object.keys(changes).length === 0) answers.delete(id)
    else answers.set(id, { changes })
  }
  return { orders: incoming.orders, answers: Object.fromEntries(answers) }
}

export function mergeAnswer(held: OrderAnswer, incoming: OrderAnswer): OrderAnswer {
  const changes = { ...held.changes }
  function mergeField<Field extends AnswerField>(field: Field) {
    const before = changes[field]
    const next = incoming.changes[field]
    if (next && (!before || next.version >= before.version)) changes[field] = next
  }
  for (const field of answerFields) mergeField(field)
  return { changes }
}

export function recordAnswer(data: OrdersData, id: string, answer: OrderAnswer): OrdersData {
  const merged = Object.hasOwn(data.answers, id) ? mergeAnswer(data.answers[id], answer) : answer
  return { ...data, answers: { ...data.answers, [id]: merged } }
}

export function shownOrders(data: OrdersData | undefined): PlacedOrder[] {
  const { orders, answers } = data ?? noOrders
  return orders.map((order) => {
    if (!Object.hasOwn(answers, order.id)) return order
    const { changes } = answers[order.id]
    const shown = { ...order }
    function applyField<Field extends AnswerField>(field: Field) {
      const change = changes[field]
      if (change && change.version > order.version) {
        shown[field] = change.value
        shown.version = Math.max(shown.version, change.version)
      }
    }
    for (const field of answerFields) applyField(field)
    return shown
  })
}

export function canTakePayment(order: PlacedOrder): boolean {
  return order.status !== 'Canceled' && (order.payment === 'Unpaid' || order.payment === 'Declined')
}

export function canCancel(order: PlacedOrder): boolean {
  return order.status === 'Placed' || order.status === 'Preparing' || order.status === 'Completed'
}

/** Completed: the drink came out wrong before pickup. HandedOver: the customer brought it back. */
export function canRemake(order: PlacedOrder): boolean {
  return order.status === 'Completed' || order.status === 'HandedOver'
}

export function refundDue(order: PlacedOrder): boolean {
  return order.status === 'Canceled' && (order.payment === 'Paid' || order.payment === 'RefundFailed')
}
