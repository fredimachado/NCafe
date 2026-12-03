import { Badge } from '@/components/ui/badge'
import { Skeleton } from '@/components/ui/skeleton'
import { formatCurrency } from '@/lib/format'
import type { Cart, Product } from './cart'

export type MenuProduct = Product & { description: string }

const tints = [
  'bg-chart-1/15 text-chart-1',
  'bg-chart-2/15 text-chart-2',
  'bg-chart-3/15 text-chart-3',
  'bg-chart-4/15 text-chart-4',
  'bg-chart-5/15 text-chart-5',
]

// Columns follow the menu's own width (container queries): the order panel and sidebar take a varying share of the viewport.
const gridClass = 'grid grid-cols-2 gap-3 @md:grid-cols-3 @md:gap-4 @2xl:grid-cols-4'

export function ProductGrid({ products, cart, onAdd }: {
  products: MenuProduct[]
  cart: Cart
  onAdd: (product: Product) => void
}) {
  return (
    <div className={gridClass}>
      {products.map((product, index) => {
        const quantity = cart.lines.find((line) => line.productId === product.id)?.quantity ?? 0
        const descriptionId = product.description ? `product-${product.id}-description` : undefined
        return (
          <button
            key={product.id}
            type="button"
            onClick={() => onAdd(product)}
            aria-label={`${product.name}, ${formatCurrency(product.price)}${quantity > 0 ? `, ${quantity} in order` : ''}`}
            // aria-label hides the button's content from assistive technology, so the description is linked.
            aria-describedby={descriptionId}
            className="group relative flex min-h-40 flex-col justify-between gap-6 rounded-xl bg-card p-4 text-left text-card-foreground shadow-xs ring-1 ring-foreground/10 outline-none select-none hover:shadow-md hover:ring-primary/30 focus-visible:ring-3 focus-visible:ring-ring/50 motion-safe:transition motion-safe:duration-150 motion-safe:hover:-translate-y-0.5 motion-safe:active:translate-y-0 motion-safe:active:scale-[0.97] sm:p-5"
          >
            <span className={`grid size-12 place-items-center rounded-full text-lg font-semibold ${tints[index % tints.length]}`}>
              {product.name.charAt(0).toUpperCase()}
            </span>
            <span className="space-y-1">
              <span className="block leading-tight font-medium wrap-break-word">{product.name}</span>
              {descriptionId && (
                <span id={descriptionId} className="line-clamp-2 block text-xs text-muted-foreground">{product.description}</span>
              )}
              <span className="block font-mono text-sm text-muted-foreground tabular-nums">{formatCurrency(product.price)}</span>
            </span>
            {quantity > 0 && (
              <Badge className="absolute top-3 right-3 h-6 min-w-6 font-mono tabular-nums animate-in zoom-in-50">
                {quantity}
              </Badge>
            )}
          </button>
        )
      })}
    </div>
  )
}

export function ProductGridSkeleton() {
  return (
    <div className={gridClass} aria-busy aria-label="Loading products">
      {Array.from({ length: 8 }, (_, index) => (
        <div key={index} className="flex min-h-40 flex-col justify-between rounded-xl bg-card p-4 ring-1 ring-foreground/10 sm:p-5">
          <Skeleton className="size-12 rounded-full" />
          <div className="space-y-2">
            <Skeleton className="h-4 w-3/4" />
            <Skeleton className="h-3.5 w-1/3" />
          </div>
        </div>
      ))}
    </div>
  )
}
