import { type JSX } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { LoaderCircle } from 'lucide-react'
import { toast } from 'sonner'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { ApiError, apiFetch, isVersionConflict } from '@/lib/api'
import { useConfig } from '@/lib/config-context'
import { formatCurrency } from '@/lib/format'
import { noOrders, ordersKey, recordAnswer, type OrdersData } from './orders'
import { approvingTestCard, decliningTestCard, payKey, paymentOutcomeSchema, refundFailingTestCard, unreachableTestCard, type PayableOrder } from './payment'

export function PayDialog({ order, onOrderChange, onClose }: {
  order: PayableOrder | null
  onOrderChange: (order: PayableOrder) => void
  onClose: () => void
}): JSX.Element {
  const { cashierBaseAddress } = useConfig()
  const queryClient = useQueryClient()
  const pay = useMutation({
    mutationKey: payKey,
    mutationFn: async ({ order, paymentToken }: {
      order: PayableOrder
      paymentToken: typeof approvingTestCard | typeof decliningTestCard | typeof refundFailingTestCard | typeof unreachableTestCard
    }) => paymentOutcomeSchema.parse(await apiFetch<unknown>(cashierBaseAddress, '/orders/pay', {
      method: 'POST',
      body: { orderId: order.id, version: order.version, paymentToken },
    })),
    onSuccess: (outcome, { order }) => {
      queryClient.setQueryData<OrdersData>(
        ordersKey,
        (data = noOrders) => recordAnswer(data, order.id, { changes: {
          payment: { value: outcome.payment, version: outcome.version },
          paymentDeclineReason: { value: outcome.declineReason, version: outcome.version },
        } }),
        { updatedAt: queryClient.getQueryState(ordersKey)?.dataUpdatedAt },
      )
      if (outcome.payment === 'Paid') {
        toast.success(`${order.customerName} paid ${formatCurrency(order.total)}`)
        onClose()
      } else {
        onOrderChange({ ...order, version: outcome.version, paymentDeclineReason: outcome.declineReason })
      }
    },
    onError: (error, { order }) => {
      if (isVersionConflict(error)) {
        onClose()
        void queryClient.refetchQueries({ queryKey: ordersKey, exact: true }, { cancelRefetch: false })
        toast.error(`${order.customerName}'s order was changed elsewhere`, { description: 'Reloading the orders.' })
        return
      }
      toast.error(`Couldn’t take payment from ${order.customerName}`, { description: error.message })
      // A server error or a lost connection may come after Cashier stored the charge request, which moved the order's
      // version on. The list is reloaded so the next Take payment sends the current version and resends that request.
      if (!(error instanceof ApiError) || error.status >= 500) {
        onClose()
        void queryClient.refetchQueries({ queryKey: ordersKey, exact: true }, { cancelRefetch: false })
      }
    },
  })
  const pending = pay.isPending
  const pendingToken = pending ? pay.variables.paymentToken : undefined

  return (
    <Dialog open={order !== null} onOpenChange={(open) => { if (!open && !pending) onClose() }}>
      <DialogContent showCloseButton={false} className="sm:max-w-md">
        {order && (
          <>
            <DialogHeader>
              <DialogTitle>Take payment</DialogTitle>
              <DialogDescription>{order.customerName} · Demo payments use a test card; no money moves.</DialogDescription>
            </DialogHeader>
            <p className="rounded-lg bg-muted px-3 py-2.5 font-mono text-lg font-semibold tabular-nums">
              {formatCurrency(order.total)}
            </p>
            {order.paymentDeclineReason && (
              <p role="alert" className="text-destructive">Declined: {order.paymentDeclineReason}</p>
            )}
            <DialogFooter className="flex-wrap">
              <Button type="button" variant="outline" disabled={pending} onClick={onClose}>Pay later</Button>
              <Button
                type="button"
                variant="outline"
                disabled={pending}
                onClick={() => pay.mutate({ order, paymentToken: decliningTestCard })}
              >
                {pendingToken === decliningTestCard && <LoaderCircle className="animate-spin" aria-hidden />}
                Use declining test card
              </Button>
              <Button
                type="button"
                variant="outline"
                disabled={pending}
                onClick={() => pay.mutate({ order, paymentToken: refundFailingTestCard })}
              >
                {pendingToken === refundFailingTestCard && <LoaderCircle className="animate-spin" aria-hidden />}
                Use refund-failing test card
              </Button>
              <Button
                type="button"
                variant="outline"
                disabled={pending}
                onClick={() => pay.mutate({ order, paymentToken: unreachableTestCard })}
              >
                {pendingToken === unreachableTestCard && <LoaderCircle className="animate-spin" aria-hidden />}
                Use unreachable test card
              </Button>
              <Button
                type="button"
                autoFocus
                disabled={pending}
                onClick={() => pay.mutate({ order, paymentToken: approvingTestCard })}
              >
                {pendingToken === approvingTestCard && <LoaderCircle className="animate-spin" aria-hidden />}
                Charge {formatCurrency(order.total)}
              </Button>
            </DialogFooter>
          </>
        )}
      </DialogContent>
    </Dialog>
  )
}
