import { useId, type ComponentProps, type JSX } from 'react'
import { RotateCw, ShoppingBag, TriangleAlert } from 'lucide-react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Empty, EmptyContent, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Skeleton } from '@/components/ui/skeleton'
import { formatCurrency } from '@/lib/format'
import { useOrders, type OrderStatus } from './orders'

const statusBadges = {
  Placed: { variant: 'outline', label: 'Placed' },
  Preparing: { variant: 'secondary', label: 'Preparing' },
  Completed: { variant: 'default', label: 'Completed' },
  HandedOver: { variant: 'ghost', label: 'Handed over' },
} satisfies Record<OrderStatus, { variant: ComponentProps<typeof Badge>['variant']; label: string }>

export function OrdersPanel(): JSX.Element {
  const titleId = useId()
  const { data, error, isError, isFetching, refetch } = useOrders()

  return (
    <section aria-labelledby={titleId} className="min-w-0">
      <Card className="gap-0 py-0 shadow-sm">
        <CardHeader className="border-b py-4">
          <CardTitle><h2 id={titleId} className="text-base font-semibold">Orders</h2></CardTitle>
          {data && isError && (
            <CardAction>
              <p role="status" className="text-sm text-muted-foreground">Not up to date, retrying</p>
            </CardAction>
          )}
        </CardHeader>

        <CardContent className="px-0">
          {data ? (
            data.length === 0 ? (
              <Empty>
                <EmptyHeader>
                  <EmptyMedia variant="icon"><ShoppingBag /></EmptyMedia>
                  <EmptyTitle>No orders yet</EmptyTitle>
                  <EmptyDescription>Placed orders and their progress appear here.</EmptyDescription>
                </EmptyHeader>
              </Empty>
            ) : (
              <ul className="divide-y">
                {data.map(({ id, customerName, items, total, status }) => (
                  <li key={id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
                    <div className="min-w-0 flex-1 wrap-anywhere">
                      <p className="font-medium">{customerName}</p>
                      <p className="text-sm text-muted-foreground">
                        {items.map(({ quantity, name }) => `${quantity} × ${name}`).join(', ')}
                      </p>
                    </div>
                    <div className="flex flex-wrap items-center gap-3">
                      <span className="font-mono text-sm font-medium tabular-nums">{formatCurrency(total)}</span>
                      <Badge variant={statusBadges[status].variant}>{statusBadges[status].label}</Badge>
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
