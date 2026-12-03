import { type JSX } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import {
  AlertDialog,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/ui/alert-dialog'
import { Button } from '@/components/ui/button'
import { useConfig } from '@/lib/config-context'
import { formatCurrency } from '@/lib/format'
import { cancelKey, recordCancellationOutcome, reloadOnVersionConflict, writeCancellation, type CancelableOrder } from './cancellation'

const descriptions: Partial<Record<CancelableOrder['status'], string>> = {
  Placed: 'Barista will drop it.',
  Preparing: 'Barista will stop preparing it.',
  Completed: 'The drink is ready and will be discarded.',
}

export function CancelOrderDialog({ order, onClose }: { order: CancelableOrder | null; onClose: () => void }): JSX.Element {
  const { cashierBaseAddress } = useConfig()
  const queryClient = useQueryClient()
  const cancel = useMutation({
    mutationKey: cancelKey,
    mutationFn: (order: CancelableOrder) => writeCancellation(cashierBaseAddress, 'cancel', order),
    onSuccess: (outcome, order) => {
      recordCancellationOutcome(queryClient, order.id, outcome, 'Canceled')
      const title = `${order.customerName}'s order is canceled`
      if (outcome.payment === 'Refunded') {
        toast.success(title, { description: `Refunded ${formatCurrency(order.total)}.` })
      } else if (outcome.payment === 'RefundFailed') {
        toast.error(`${title}, but the refund failed`, {
          description: [outcome.refundFailureReason, 'Retry the refund from the Orders list.'].filter(Boolean).join(' '),
        })
      } else {
        toast.success(title)
      }
      onClose()
    },
    onError: (error, order) => {
      if (reloadOnVersionConflict(queryClient, error, order.customerName, onClose)) return
      toast.error(`Couldn’t cancel ${order.customerName}'s order`, { description: error.message })
    },
  })

  return (
    <AlertDialog open={order !== null} onOpenChange={(open) => { if (!open && !cancel.isPending) onClose() }}>
      <AlertDialogContent size="sm">
        {order && (
          <>
            <AlertDialogHeader>
              <AlertDialogTitle>Cancel {order.customerName}'s order?</AlertDialogTitle>
              <AlertDialogDescription>
                {descriptions[order.status]}
                {order.payment === 'Paid' && ` ${formatCurrency(order.total)} is refunded to the card.`}
              </AlertDialogDescription>
            </AlertDialogHeader>
            <AlertDialogFooter>
              <AlertDialogCancel disabled={cancel.isPending}>Keep order</AlertDialogCancel>
              <Button variant="destructive" disabled={cancel.isPending} onClick={() => cancel.mutate(order)}>
                Cancel order
              </Button>
            </AlertDialogFooter>
          </>
        )}
      </AlertDialogContent>
    </AlertDialog>
  )
}
