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
import { reloadOnVersionConflict } from './cancellation'
import { recordRemakeOutcome, remakeKey, writeRemake, type RemakableOrder } from './remake'

export function RemakeOrderDialog({ order, onClose }: { order: RemakableOrder | null; onClose: () => void }): JSX.Element {
  const { cashierBaseAddress } = useConfig()
  const queryClient = useQueryClient()
  const remake = useMutation({
    mutationKey: remakeKey,
    mutationFn: (order: RemakableOrder) => writeRemake(cashierBaseAddress, order),
    onSuccess: (outcome, order) => {
      recordRemakeOutcome(queryClient, order.id, outcome)
      toast.success(`${order.customerName}'s order is being remade`)
      onClose()
    },
    onError: (error, order) => {
      if (reloadOnVersionConflict(queryClient, error, order.customerName, onClose)) return
      toast.error(`Couldn’t remake ${order.customerName}'s order`, { description: error.message })
    },
  })

  return (
    <AlertDialog open={order !== null} onOpenChange={(open) => { if (!open && !remake.isPending) onClose() }}>
      <AlertDialogContent size="sm">
        {order && (
          <>
            <AlertDialogHeader>
              <AlertDialogTitle>Remake {order.customerName}'s order?</AlertDialogTitle>
              <AlertDialogDescription>
                Barista makes it again at no charge. It leaves the pickup board until it is ready again.
              </AlertDialogDescription>
            </AlertDialogHeader>
            <AlertDialogFooter>
              <AlertDialogCancel disabled={remake.isPending}>Keep order</AlertDialogCancel>
              <Button disabled={remake.isPending} onClick={() => remake.mutate(order)}>Remake order</Button>
            </AlertDialogFooter>
          </>
        )}
      </AlertDialogContent>
    </AlertDialog>
  )
}
