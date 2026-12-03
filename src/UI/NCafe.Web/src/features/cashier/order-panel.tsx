import { useId, useState } from 'react'
import { Minus, Plus, ShoppingBag, Trash2 } from 'lucide-react'
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/ui/alert-dialog'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardFooter, CardHeader, CardTitle } from '@/components/ui/card'
import { Empty, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { formatCurrency } from '@/lib/format'
import { cartItemsLabel, cartTotal, type Cart, type CartLine, type Product } from './cart'

export function OrderPanel({ cart, generation, isAdding, onAdd, onDecrement, onRemove, onCheckout, onCancel, className }: {
  cart: Cart
  /** The cart's current order generation; the Remove dialog is open only in the generation it opened in. */
  generation: number
  /** While an add on a line is pending, its quantity is not settled, so it cannot be decremented or removed yet. */
  isAdding: (productId: string) => boolean
  onAdd: (product: Product) => void
  onDecrement: (line: CartLine) => void
  onRemove: (line: CartLine, openedIn: number) => void
  onCheckout: () => void
  onCancel: (openedIn: number) => void
  className?: string
}) {
  const titleId = useId()
  const [cancelingIn, setCancelingIn] = useState<number | null>(null)
  // openedIn is null once the dialog closes; the line stays so the closing dialog keeps its text.
  const [removing, setRemoving] = useState<{ line: CartLine; openedIn: number | null } | null>(null)
  // The line as it is now: a pending add that settles while the dialog is open changes the quantity to remove.
  const current = removing && cart.lines.find((line) => line.productId === removing.line.productId)
  const shown = current ?? removing?.line
  // A refused add can take the line away while the dialog is open: it closes, and does not reopen if the line returns.
  if (cancelingIn !== null && cart.lines.length === 0) setCancelingIn(null)
  if (removing?.openedIn != null && !current) {
    setRemoving({ ...removing, openedIn: null })
  }

  return (
    <section aria-labelledby={titleId} className={className}>
      <Card className="gap-0 py-0 shadow-sm">
        <CardHeader className="border-b py-4">
          <CardTitle><h2 id={titleId} className="text-base font-semibold">Current order</h2></CardTitle>
          {cart.lines.length > 0 && <CardAction><Badge variant="secondary">{cartItemsLabel(cart)}</Badge></CardAction>}
        </CardHeader>

        <CardContent className="px-0">
          {cart.lines.length === 0 ? (
            <Empty className="py-12">
              <EmptyHeader>
                <EmptyMedia variant="icon"><ShoppingBag /></EmptyMedia>
                <EmptyTitle>No items yet</EmptyTitle>
                <EmptyDescription>Tap a product to start an order</EmptyDescription>
              </EmptyHeader>
            </Empty>
          ) : (
            <ul className="max-h-[50svh] divide-y overflow-y-auto">
              {cart.lines.map((line) => (
                <li key={line.productId} className="flex items-center gap-3 px-4 py-3 animate-in fade-in slide-in-from-top-1">
                  <div className="min-w-0 flex-1">
                    <p className="truncate font-medium">{line.name}</p>
                    <p className="font-mono text-xs text-muted-foreground tabular-nums">{formatCurrency(line.unitPrice)} each</p>
                  </div>
                  <div className="flex items-center rounded-lg bg-muted p-0.5">
                    <Button
                      variant="ghost"
                      size="icon-xs"
                      aria-label={`Remove one ${line.name}`}
                      disabled={isAdding(line.productId)}
                      onClick={() => onDecrement(line)}
                    >
                      <Minus />
                    </Button>
                    <span className="w-7 text-center font-mono text-sm tabular-nums">{line.quantity}</span>
                    <Button
                      variant="ghost"
                      size="icon-xs"
                      aria-label={`Add one ${line.name}`}
                      onClick={() => onAdd({ id: line.productId, name: line.name, price: line.unitPrice })}
                    >
                      <Plus />
                    </Button>
                  </div>
                  <span className="w-16 text-right font-mono text-sm font-medium tabular-nums">
                    {formatCurrency(line.quantity * line.unitPrice)}
                  </span>
                  <Button
                    variant="ghost"
                    size="icon-sm"
                    aria-label={`Remove ${line.name}`}
                    className="text-muted-foreground hover:text-destructive"
                    onClick={() => setRemoving({ line, openedIn: generation })}
                  >
                    <Trash2 />
                  </Button>
                </li>
              ))}
            </ul>
          )}
        </CardContent>

        <CardFooter className="flex-col items-stretch gap-4 border-t bg-muted/40 py-4">
          <div className="flex items-baseline justify-between">
            <span className="text-sm text-muted-foreground">Total</span>
            <span className="font-mono text-2xl font-semibold tracking-tight tabular-nums">{formatCurrency(cartTotal(cart))}</span>
          </div>
          <Button size="lg" className="h-11 w-full text-base" disabled={cart.lines.length === 0} onClick={onCheckout}>
            Place order
          </Button>
          <Button variant="ghost" disabled={cart.lines.length === 0} onClick={() => setCancelingIn(generation)}>
            Cancel order
          </Button>
        </CardFooter>
      </Card>

      <AlertDialog open={cancelingIn === generation} onOpenChange={(open) => { if (!open) setCancelingIn(null) }}>
        <AlertDialogContent size="sm">
          <AlertDialogHeader>
            <AlertDialogTitle>Cancel this order?</AlertDialogTitle>
            <AlertDialogDescription>{cartItemsLabel(cart)} will be discarded.</AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Keep order</AlertDialogCancel>
            <AlertDialogAction
              variant="destructive"
              onClick={() => { if (cancelingIn !== null) onCancel(cancelingIn) }}
            >
              Cancel order
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>

      <AlertDialog
        open={removing?.openedIn === generation}
        onOpenChange={(open) => { if (!open) setRemoving((current) => current && { ...current, openedIn: null }) }}
      >
        <AlertDialogContent size="sm">
          <AlertDialogHeader>
            <AlertDialogTitle>Remove {shown?.name}?</AlertDialogTitle>
            <AlertDialogDescription>
              {shown && `${shown.quantity} × ${shown.name} will be taken off this order.`}
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction
              variant="destructive"
              disabled={!current || isAdding(current.productId)}
              onClick={() => { if (current && removing?.openedIn != null) onRemove(current, removing.openedIn) }}
            >
              Remove
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </section>
  )
}
