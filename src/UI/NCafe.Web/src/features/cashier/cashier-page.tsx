import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { RotateCw, ShoppingBag, TriangleAlert } from 'lucide-react'
import { Link } from 'react-router'
import { z } from 'zod'
import { PageHeader } from '@/components/page-header'
import { Button } from '@/components/ui/button'
import { Empty, EmptyContent, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Sheet, SheetContent, SheetHeader, SheetTitle } from '@/components/ui/sheet'
import { apiFetch } from '@/lib/api'
import { useConfig } from '@/lib/config-context'
import { formatCurrency } from '@/lib/format'
import { stations } from '@/lib/stations'
import { CancelOrderDialog } from './cancel-order-dialog'
import type { CancelableOrder } from './cancellation'
import { cartItemsLabel, cartTotal } from './cart'
import { OrderPanel } from './order-panel'
import { OrdersPanel } from './orders-panel'
import { PayDialog } from './pay-dialog'
import type { PayableOrder } from './payment'
import { PlaceOrderDialog } from './place-order-dialog'
import { ProductGrid, ProductGridSkeleton } from './product-grid'
import type { RemakableOrder } from './remake'
import { RemakeOrderDialog } from './remake-order-dialog'
import { useCart } from './use-cart'

const { title, description } = stations.cashier

const productsSchema = z.array(z.object({ id: z.string(), name: z.string(), description: z.string(), price: z.number() }))

export function CashierPage() {
  const { cashierBaseAddress } = useConfig()
  const products = useQuery({
    queryKey: ['cashier', 'products'],
    queryFn: async () => productsSchema.parse(await apiFetch<unknown>(cashierBaseAddress, 'products')),
  })
  const { cart, generation, isAdding, hasPendingAdds, add, decrement, remove, place, cancel } = useCart(cashierBaseAddress)
  const [sheetOpen, setSheetOpen] = useState(false)
  // The generation the checkout dialog opened in: it is open only while that generation is current.
  const [placingIn, setPlacingIn] = useState<number | null>(null)
  const [canceling, setCanceling] = useState<CancelableOrder | null>(null)
  const [remaking, setRemaking] = useState<RemakableOrder | null>(null)
  const [paying, setPaying] = useState<PayableOrder | null>(null)
  const itemsLabel = cartItemsLabel(cart)
  const total = cartTotal(cart)

  const panel = (
    <OrderPanel
      cart={cart}
      generation={generation}
      isAdding={isAdding}
      onAdd={add}
      onDecrement={decrement}
      onRemove={remove}
      onCancel={(openedIn) => void cancel(openedIn)}
      onCheckout={() => { setSheetOpen(false); setPlacingIn(generation) }}
    />
  )

  return (
    <>
      <PageHeader title={title} description={description} />

      <div className="grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_340px] xl:grid-cols-[minmax(0,1fr)_380px] xl:gap-8">
        <div className="grid gap-6 pb-24 lg:pb-0">
          <section aria-label="Menu" className="@container">
            {products.isPending ? (
              <ProductGridSkeleton />
            ) : products.isError ? (
              <Empty className="min-h-64 border bg-card">
                <EmptyHeader>
                  <EmptyMedia variant="icon"><TriangleAlert /></EmptyMedia>
                  <EmptyTitle>Couldn’t load products</EmptyTitle>
                  <EmptyDescription>{products.error.message}</EmptyDescription>
                </EmptyHeader>
                <EmptyContent>
                  <Button variant="outline" onClick={() => products.refetch()} disabled={products.isFetching}>
                    <RotateCw className={products.isFetching ? 'animate-spin' : undefined} aria-hidden />
                    Retry
                  </Button>
                </EmptyContent>
              </Empty>
            ) : products.data.length === 0 ? (
              <Empty className="min-h-64 border bg-card">
                <EmptyHeader>
                  <EmptyMedia variant="icon"><ShoppingBag /></EmptyMedia>
                  <EmptyTitle>No products yet</EmptyTitle>
                  <EmptyDescription>Add products to the menu in Admin, then come back to take orders.</EmptyDescription>
                </EmptyHeader>
                <EmptyContent>
                  <Button asChild><Link to={stations.admin.path}>Go to Admin</Link></Button>
                </EmptyContent>
              </Empty>
            ) : (
              <ProductGrid products={products.data} cart={cart} onAdd={add} />
            )}
          </section>
          <OrdersPanel onTakePayment={setPaying} onCancel={setCanceling} onRemake={setRemaking} />
        </div>

        <aside className="sticky top-6 hidden lg:block">{panel}</aside>
      </div>

      {cart.lines.length > 0 && (
        <div className="fixed inset-x-4 bottom-4 z-40 lg:hidden animate-in fade-in slide-in-from-bottom-4">
          <Button size="lg" className="h-12 w-full rounded-xl text-base shadow-lg" onClick={() => setSheetOpen(true)}>
            <ShoppingBag aria-hidden />
            {`View order · ${itemsLabel} · ${formatCurrency(total)}`}
          </Button>
        </div>
      )}

      <Sheet open={sheetOpen} onOpenChange={setSheetOpen}>
        <SheetContent side="bottom" aria-describedby={undefined} className="max-h-[90svh] gap-0 overflow-y-auto rounded-t-2xl p-3 pt-12">
          <SheetHeader className="sr-only"><SheetTitle>Current order</SheetTitle></SheetHeader>
          {panel}
        </SheetContent>
      </Sheet>

      {/* The key gives each generation a fresh form, so a name typed for an ended order is not kept. */}
      <PlaceOrderDialog
        key={generation}
        open={placingIn === generation}
        onOpenChange={(open) => setPlacingIn(open ? generation : null)}
        itemsLabel={itemsLabel}
        total={total}
        confirming={hasPendingAdds}
        onPlace={async (customerName) => {
          const outcome = await place(customerName, generation)
          if (outcome.kind === 'placed') setPaying(outcome.order)
          return outcome.kind !== 'kept'
        }}
      />
      <CancelOrderDialog order={canceling} onClose={() => setCanceling(null)} />
      <RemakeOrderDialog order={remaking} onClose={() => setRemaking(null)} />
      <PayDialog order={paying} onOrderChange={setPaying} onClose={() => setPaying(null)} />
    </>
  )
}
