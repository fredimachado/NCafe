import { zodResolver } from '@hookform/resolvers/zod'
import { LoaderCircle } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Field, FieldError, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { formatCurrency } from '@/lib/format'

const schema = z.object({ customerName: z.string().trim().min(1, 'Enter the customer’s name') })

export function PlaceOrderDialog({ open, onOpenChange, itemsLabel, total, confirming, onPlace }: {
  open: boolean
  onOpenChange: (open: boolean) => void
  itemsLabel: string
  total: number
  /** An add is still pending, so the total may still move to the price the order stores; the order is not placed yet. */
  confirming: boolean
  /** Resolves true to close the dialog: the order was placed, or it ended (a version conflict, or before it was sent). */
  onPlace: (customerName: string) => Promise<boolean>
}) {
  const form = useForm({ resolver: zodResolver(schema), defaultValues: { customerName: '' } })
  const { isSubmitting, errors } = form.formState

  function changeOpen(next: boolean) {
    if (isSubmitting) return
    if (!next) form.reset()
    onOpenChange(next)
  }

  const submit = form.handleSubmit(async ({ customerName }) => {
    if (await onPlace(customerName)) {
      form.reset()
      onOpenChange(false)
    }
  })

  return (
    <Dialog open={open} onOpenChange={changeOpen}>
      <DialogContent>
        <form onSubmit={submit} noValidate className="grid gap-5">
          <DialogHeader>
            <DialogTitle>Place order</DialogTitle>
            <DialogDescription>Who is this order for?</DialogDescription>
          </DialogHeader>

          <Field data-invalid={Boolean(errors.customerName)}>
            <FieldLabel htmlFor="customer-name">Customer name</FieldLabel>
            <Input
              id="customer-name"
              autoFocus
              autoComplete="off"
              placeholder="e.g. Ana"
              aria-invalid={Boolean(errors.customerName)}
              {...form.register('customerName')}
            />
            <FieldError errors={[errors.customerName]} />
          </Field>

          <div className="flex items-baseline justify-between rounded-lg bg-muted px-3 py-2.5">
            <span className="text-sm text-muted-foreground">{itemsLabel}</span>
            <span className="font-mono text-lg font-semibold tabular-nums">{formatCurrency(total)}</span>
          </div>
          <p role="status" className="text-sm text-muted-foreground empty:hidden">
            {confirming && 'Confirming prices with the order…'}
          </p>

          <DialogFooter>
            <DialogClose asChild>
              <Button type="button" variant="outline" disabled={isSubmitting}>Cancel</Button>
            </DialogClose>
            <Button type="submit" disabled={isSubmitting || confirming}>
              {isSubmitting && <LoaderCircle className="animate-spin" aria-hidden />}
              Place order
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
