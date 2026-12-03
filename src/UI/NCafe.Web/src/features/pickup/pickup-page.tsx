import { useId, type JSX } from 'react'
import { useMutation, useMutationState, useQueryClient } from '@tanstack/react-query'
import { HandPlatter, RotateCw, TriangleAlert } from 'lucide-react'
import { toast } from 'sonner'
import { PageHeader } from '@/components/page-header'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Empty, EmptyContent, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Skeleton } from '@/components/ui/skeleton'
import { apiFetch, isVersionConflict } from '@/lib/api'
import { useConfig } from '@/lib/config-context'
import { pendingOrderId } from '@/lib/order-mutations'
import { stations } from '@/lib/stations'
import { awaitingPickup, noPickup, readyOrdersKey, recordMovedPast, useReadyOrders, type PickupData, type ReadyOrder } from './ready-orders'

const { title, description } = stations.pickup
const handOverKey = ['cashier', 'hand-over']

export function PickupPage(): JSX.Element {
  const sectionId = useId()
  const { cashierBaseAddress } = useConfig()
  const queryClient = useQueryClient()
  const ready = useReadyOrders()
  const shown = awaitingPickup(ready.data)
  const moveOn = (order: ReadyOrder) =>
    queryClient.setQueryData<PickupData>(
      readyOrdersKey,
      (data = noPickup) => recordMovedPast(data, order),
      // Only a GET can confirm the list. Manual writes reset the status but preserve the error timestamp.
      { updatedAt: queryClient.getQueryState(readyOrdersKey)?.dataUpdatedAt },
    )

  // Option callbacks still record the result if someone leaves the board while the POST is pending.
  const handOver = useMutation({
    mutationKey: handOverKey,
    mutationFn: ({ id, version }: ReadyOrder) =>
      apiFetch<void>(cashierBaseAddress, '/orders/hand-over', { method: 'POST', body: { orderId: id, version } }),
    onSuccess: (_data, order) => {
      moveOn(order)
      toast.success(`Handed over to ${order.customerName}`)
    },
    onError: (error, order) => {
      if (isVersionConflict(error)) {
        moveOn(order)
        void queryClient.refetchQueries({ queryKey: readyOrdersKey, exact: true }, { cancelRefetch: false })
        toast.error(`${order.customerName}'s order was changed elsewhere`, { description: 'Reloading the board.' })
        return
      }
      toast.error(`Could not hand over ${order.customerName}'s order`, { description: error.message })
    },
  })
  const pendingIds = useMutationState({
    filters: { mutationKey: handOverKey, status: 'pending' },
    select: pendingOrderId,
  })

  return (
    <>
      <PageHeader title={title} description={description} actions={<Badge>{shown.length} ready</Badge>} />
      <section aria-labelledby={sectionId} className="space-y-4">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id={sectionId} className="text-lg font-semibold tracking-tight">Ready for pickup</h2>
          {ready.data && (ready.isError || ready.errorUpdatedAt > ready.dataUpdatedAt) && (
            <p role="status" className="text-sm text-muted-foreground">Not up to date, retrying</p>
          )}
        </div>
        {ready.data ? (
          shown.length === 0 ? (
            <Empty>
              <EmptyHeader>
                <EmptyMedia variant="icon"><HandPlatter /></EmptyMedia>
                <EmptyTitle>No orders ready</EmptyTitle>
                <EmptyDescription>Prepared and paid orders appear here with the customer's name.</EmptyDescription>
              </EmptyHeader>
            </Empty>
          ) : (
            <ul aria-live="polite" className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
              {shown.map((order) => (
                <li key={order.id}>
                  <ReadyOrderCard order={order} pending={pendingIds.includes(order.id)} onHandOver={() => handOver.mutate(order)} />
                </li>
              ))}
            </ul>
          )
        ) : ready.isError ? (
          <Empty role="alert">
            <EmptyHeader>
              <EmptyMedia variant="icon"><TriangleAlert /></EmptyMedia>
              <EmptyTitle>Couldn't load ready orders</EmptyTitle>
              <EmptyDescription>{ready.error.message}</EmptyDescription>
            </EmptyHeader>
            <EmptyContent>
              <Button variant="outline" onClick={() => ready.refetch({ cancelRefetch: false })} disabled={ready.isFetching}>
                <RotateCw className={ready.isFetching ? 'animate-spin' : undefined} aria-hidden />
                Retry
              </Button>
            </EmptyContent>
          </Empty>
        ) : (
          <div role="status" aria-busy aria-label="Loading ready orders">
            <Skeleton aria-hidden className="h-28 w-full sm:w-1/2 xl:w-1/3" />
          </div>
        )}
      </section>
    </>
  )
}

function ReadyOrderCard({ order, pending, onHandOver }: { order: ReadyOrder; pending: boolean; onHandOver: () => void }) {
  const nameId = useId()
  return (
    <Card role="article" aria-labelledby={nameId} className="h-full shadow-sm">
      <CardHeader>
        <CardTitle><h3 id={nameId} className="wrap-anywhere text-3xl font-semibold">{order.customerName}</h3></CardTitle>
        <CardDescription className="wrap-anywhere">
          {order.items.map(({ quantity, name }) => `${quantity} × ${name}`).join(', ')}
        </CardDescription>
        <CardAction>
          <Button aria-label={`Hand over to ${order.customerName}`} disabled={pending} aria-busy={pending} onClick={onHandOver}>
            Hand over
          </Button>
        </CardAction>
      </CardHeader>
    </Card>
  )
}
