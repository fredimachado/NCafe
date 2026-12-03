import { useId, type ComponentProps, type JSX } from 'react'
import { useMutation, useMutationState, useQueryClient } from '@tanstack/react-query'
import { RotateCw, ShoppingBag, TriangleAlert } from 'lucide-react'
import { toast } from 'sonner'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Empty, EmptyContent, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Skeleton } from '@/components/ui/skeleton'
import { useConfig } from '@/lib/config-context'
import { pendingOrderId } from '@/lib/order-mutations'
import { formatCurrency, remakeLabel } from '@/lib/format'
import { cancelKey, recordCancellationOutcome, refundKey, reloadOnVersionConflict, writeCancellation, type CancelableOrder } from './cancellation'
import { canCancel, canRemake, canTakePayment, refundDue, shownOrders, useOrders, type OrderStatus, type PaymentStatus } from './orders'
import type { PayableOrder } from './payment'
import { remakeKey, type RemakableOrder } from './remake'

const statusBadges = {
  Placed: { variant: 'outline', label: 'Placed' },
  Preparing: { variant: 'secondary', label: 'Preparing' },
  Completed: { variant: 'default', label: 'Completed' },
  HandedOver: { variant: 'ghost', label: 'Handed over' },
  Canceled: { variant: 'outline', label: 'Canceled' },
} satisfies Record<OrderStatus, { variant: ComponentProps<typeof Badge>['variant']; label: string }>

const paymentBadges = {
  Unpaid: { variant: 'outline', label: 'Unpaid' },
  Declined: { variant: 'destructive', label: 'Payment declined' },
  Paid: { variant: 'secondary', label: 'Paid' },
  RefundFailed: { variant: 'destructive', label: 'Refund failed' },
  Refunded: { variant: 'secondary', label: 'Refunded' },
} satisfies Record<PaymentStatus, { variant: ComponentProps<typeof Badge>['variant']; label: string }>

export function OrdersPanel({ onTakePayment, onCancel, onRemake }: {
  onTakePayment: (order: PayableOrder) => void
  onCancel: (order: CancelableOrder) => void
  onRemake: (order: RemakableOrder) => void
}): JSX.Element {
  const titleId = useId()
  const { data, dataUpdatedAt, error, errorUpdatedAt, isError, isFetching, refetch } = useOrders()
  const shown = shownOrders(data)
  const { cashierBaseAddress } = useConfig()
  const queryClient = useQueryClient()
  const cancelingIds = useMutationState({ filters: { mutationKey: cancelKey, status: 'pending' }, select: pendingOrderId })
  const refundingIds = useMutationState({ filters: { mutationKey: refundKey, status: 'pending' }, select: pendingOrderId })
  const remakingIds = useMutationState({ filters: { mutationKey: remakeKey, status: 'pending' }, select: pendingOrderId })
  const refund = useMutation({
    mutationKey: refundKey,
    mutationFn: (order: CancelableOrder) => writeCancellation(cashierBaseAddress, 'refund', order),
    onSuccess: (outcome, order) => {
      recordCancellationOutcome(queryClient, order.id, outcome)
      if (outcome.payment === 'Refunded') {
        toast.success(`Refunded ${formatCurrency(order.total)} to ${order.customerName}`)
      } else if (outcome.payment === 'RefundFailed') {
        toast.error(`The refund to ${order.customerName} failed again`, { description: outcome.refundFailureReason ?? undefined })
      }
    },
    onError: (error, order) => {
      if (reloadOnVersionConflict(queryClient, error, order.customerName)) return
      toast.error(`Couldn’t refund ${order.customerName}'s order`, { description: error.message })
    },
  })

  return (
    <section aria-labelledby={titleId} className="min-w-0">
      <Card className="gap-0 py-0 shadow-sm">
        <CardHeader className="border-b py-4">
          <CardTitle><h2 id={titleId} className="text-base font-semibold">Orders</h2></CardTitle>
          {data && (isError || errorUpdatedAt > dataUpdatedAt) && (
            <CardAction>
              <p role="status" className="text-sm text-muted-foreground">Not up to date, retrying</p>
            </CardAction>
          )}
        </CardHeader>

        <CardContent className="px-0">
          {data ? (
            shown.length === 0 ? (
              <Empty>
                <EmptyHeader>
                  <EmptyMedia variant="icon"><ShoppingBag /></EmptyMedia>
                  <EmptyTitle>No orders yet</EmptyTitle>
                  <EmptyDescription>Placed orders and their progress appear here.</EmptyDescription>
                </EmptyHeader>
              </Empty>
            ) : (
              <ul className="divide-y">
                {shown.map((order) => (
                  <li key={order.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
                    <div className="min-w-0 flex-1 wrap-anywhere">
                      <p className="font-medium">{order.customerName}</p>
                      <p className="text-sm text-muted-foreground">
                        {order.items.map(({ quantity, name }) => `${quantity} × ${name}`).join(', ')}
                      </p>
                      {order.payment === 'Declined' && order.paymentDeclineReason && (
                        <p className="text-sm text-destructive">{order.paymentDeclineReason}</p>
                      )}
                      {order.payment === 'RefundFailed' && order.refundFailureReason && (
                        <p className="text-sm text-destructive">{order.refundFailureReason}</p>
                      )}
                    </div>
                    <div className="flex flex-wrap items-center gap-3">
                      <span className="font-mono text-sm font-medium tabular-nums">{formatCurrency(order.total)}</span>
                      {order.payment === 'Paid' && refundDue(order) ? (
                        <Badge variant="destructive">Refund due</Badge>
                      ) : (
                        <Badge variant={paymentBadges[order.payment].variant}>{paymentBadges[order.payment].label}</Badge>
                      )}
                      <Badge variant={statusBadges[order.status].variant}>{statusBadges[order.status].label}</Badge>
                      {order.remake > 0 && <Badge variant="outline">{remakeLabel(order.remake)}</Badge>}
                      {canTakePayment(order) && (
                        <Button
                          type="button"
                          variant="outline"
                          size="sm"
                          aria-label={`Take payment from ${order.customerName}`}
                          onClick={() => onTakePayment(order)}
                        >
                          Take payment
                        </Button>
                      )}
                      {canRemake(order) && !remakingIds.includes(order.id) && (
                        <Button
                          type="button"
                          variant="outline"
                          size="sm"
                          aria-label={`Remake ${order.customerName}'s order`}
                          onClick={() => onRemake(order)}
                        >
                          Remake
                        </Button>
                      )}
                      {canCancel(order) && !cancelingIds.includes(order.id) && (
                        <Button
                          type="button"
                          variant="ghost"
                          size="sm"
                          aria-label={`Cancel ${order.customerName}'s order`}
                          onClick={() => onCancel(order)}
                        >
                          Cancel
                        </Button>
                      )}
                      {refundDue(order) && (
                        <Button
                          type="button"
                          variant="outline"
                          size="sm"
                          disabled={refundingIds.includes(order.id)}
                          onClick={() => refund.mutate(order)}
                        >
                          Retry refund
                        </Button>
                      )}
                    </div>
                  </li>
                ))}
              </ul>
            )
          ) : isError ? (
            <Empty role="alert">
              <EmptyHeader>
                <EmptyMedia variant="icon"><TriangleAlert /></EmptyMedia>
                <EmptyTitle>Couldn’t load orders</EmptyTitle>
                <EmptyDescription>{error.message}</EmptyDescription>
              </EmptyHeader>
              <EmptyContent>
                <Button variant="outline" onClick={() => refetch()} disabled={isFetching}>
                  <RotateCw className={isFetching ? 'animate-spin' : undefined} aria-hidden />
                  Retry
                </Button>
              </EmptyContent>
            </Empty>
          ) : (
            <div role="status" aria-busy aria-label="Loading orders" className="divide-y">
              {[0, 1, 2].map((row) => (
                <div key={row} aria-hidden className="flex items-center justify-between gap-3 px-4 py-3">
                  <div className="grid gap-2">
                    <Skeleton className="h-4 w-24" />
                    <Skeleton className="h-3 w-32" />
                  </div>
                  <Skeleton className="h-5 w-20" />
                </div>
              ))}
            </div>
          )}
        </CardContent>
      </Card>
    </section>
  )
}
