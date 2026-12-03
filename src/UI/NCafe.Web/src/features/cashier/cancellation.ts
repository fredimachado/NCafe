import type { QueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { z } from 'zod'
import { apiFetch, isVersionConflict } from '@/lib/api'
import { noOrders, ordersKey, paymentStatuses, recordAnswer, type OrdersData, type PlacedOrder } from './orders'

export const cancelKey = ['cashier', 'cancel']
export const refundKey = ['cashier', 'refund']
export const cancellationOutcomeSchema = z.object({
  version: z.number().int().nonnegative(),
  payment: z.enum(paymentStatuses),
  refundFailureReason: z.string().nullable(),
})
export type CancelableOrder = Pick<PlacedOrder, 'id' | 'version' | 'customerName' | 'total' | 'payment' | 'status'>

export async function writeCancellation(baseAddress: string, action: 'cancel' | 'refund', { id, version }: CancelableOrder) {
  return cancellationOutcomeSchema.parse(await apiFetch<unknown>(baseAddress, `/orders/${action}`, {
    body: { orderId: id, version },
  }))
}

export function recordCancellationOutcome(
  queryClient: QueryClient,
  id: string,
  { version, payment, refundFailureReason }: z.infer<typeof cancellationOutcomeSchema>,
  status?: 'Canceled',
) {
  queryClient.setQueryData<OrdersData>(
    ordersKey,
    (data = noOrders) => recordAnswer(data, id, { changes: {
      ...(status && { status: { value: status, version } }),
      payment: { value: payment, version },
      refundFailureReason: { value: refundFailureReason, version },
    } }),
    { updatedAt: queryClient.getQueryState(ordersKey)?.dataUpdatedAt },
  )
}

export function reloadOnVersionConflict(queryClient: QueryClient, error: Error, customerName: string, onConflict?: () => void) {
  if (!isVersionConflict(error)) return false
  onConflict?.()
  void queryClient.refetchQueries({ queryKey: ordersKey, exact: true }, { cancelRefetch: false })
  toast.error(`${customerName}'s order was changed elsewhere`, { description: 'Reloading the orders.' })
  return true
}
