import { useEffect, useRef, useState } from 'react'
import { replaceEqualDeep, useMutation, useMutationState, useQuery, useQueryClient, type Mutation } from '@tanstack/react-query'
import { CircleAlert, RotateCw } from 'lucide-react'
import { toast } from 'sonner'
import { PageHeader } from '@/components/page-header'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardFooter, CardHeader } from '@/components/ui/card'
import {
  Empty, EmptyContent, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle,
} from '@/components/ui/empty'
import { Skeleton } from '@/components/ui/skeleton'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { apiFetch, isVersionConflict } from '@/lib/api'
import { useConfig } from '@/lib/config-context'
import { stations } from '@/lib/stations'
import { OrderTicket } from './order-ticket'
import { keepNewerVersions, ordersSchema, removeOrder, startedSchema, upsertOrder, type BaristaOrder } from './orders'
import { useOrderHub } from './use-order-hub'

const { title, description, icon: Coffee } = stations.barista
const ordersKey = ['barista', 'orders']
const preparedKey = ['barista', 'prepared']
const startedKey = ['barista', 'started']
const ticketGrid = 'grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-3 2xl:grid-cols-4'

const liveStatus = {
  connecting: { label: 'Connecting…', dot: 'bg-amber-500' },
  connected: { label: 'Live', dot: 'bg-emerald-500 motion-safe:animate-pulse' },
  reconnecting: { label: 'Reconnecting…', dot: 'bg-amber-500' },
  disconnected: { label: 'Offline', dot: 'bg-red-500' },
}

export function BaristaPage() {
  const { baristaBaseAddress } = useConfig()
  const queryClient = useQueryClient()
  const [now, setNow] = useState(() => new Date())
  const changesDuringFetch = useRef<Map<string, BaristaOrder | null> | undefined>(undefined)

  useEffect(() => {
    const timer = setInterval(() => setNow(new Date()), 30_000)
    return () => clearInterval(timer)
  }, [])

  const orders = useQuery({
    queryKey: ordersKey,
    queryFn: async ({ signal }) => {
      const changes = new Map<string, BaristaOrder | null>()
      changesDuringFetch.current = changes
      try {
        const response = await apiFetch<BaristaOrder[]>(baristaBaseAddress, 'orders', { signal })
        let list = ordersSchema.parse(response)
        for (const [id, order] of changes) {
          list = order ? upsertOrder(list, order) : removeOrder(list, id)
        }
        return list
      } finally {
        if (changesDuringFetch.current === changes) changesDuringFetch.current = undefined
      }
    },
    // A lagging GET must not bring back the Start button or a stale version for a ticket whose start was confirmed.
    // The merge runs when the result is written, not in queryFn, so a start confirmed between the two is kept.
    // The cache only ever holds orders parsed by ordersSchema.
    structuralSharing: (oldData, newData) =>
      replaceEqualDeep(oldData, keepNewerVersions(newData as BaristaOrder[], (oldData as BaristaOrder[] | undefined) ?? [])),
  })

  const connection = useOrderHub(baristaBaseAddress, {
    onOrder(order) {
      changesDuringFetch.current?.set(order.id, order)
      const current = queryClient.getQueryData<BaristaOrder[]>(ordersKey) ?? []
      queryClient.setQueryData(ordersKey, (list: BaristaOrder[] = []) => upsertOrder(list, order))
      if (!current.some(({ id }) => id === order.id)) toast.info(`New order · ${order.customerName}`)
    },
    onReconnected() {
      void queryClient.invalidateQueries({ queryKey: ordersKey })
    },
  })

  const complete = useMutation({
    mutationKey: preparedKey,
    mutationFn: ({ id, version }: BaristaOrder) =>
      apiFetch<void>(baristaBaseAddress, 'orders/prepared', { method: 'POST', body: { orderId: id, version } }),
    onMutate: async ({ id }) => {
      await queryClient.cancelQueries({ queryKey: ordersKey })
      const snapshot = queryClient.getQueryData<BaristaOrder[]>(ordersKey)
      queryClient.setQueryData(ordersKey, (list: BaristaOrder[] = []) => removeOrder(list, id))
      return snapshot?.find((order) => order.id === id)
    },
    onSuccess: (_data, order) => {
      changesDuringFetch.current?.set(order.id, null)
      queryClient.setQueryData(ordersKey, (list: BaristaOrder[] = []) => removeOrder(list, order.id))
      toast.success(`${order.customerName}'s order is ready`)
    },
    onError: (error, order, snapshot) => {
      if (isVersionConflict(error)) {
        // The ticket is out of date; the reload shows the order as it is now, so the snapshot is not restored.
        void queryClient.invalidateQueries({ queryKey: ordersKey })
        toast.error(`${order.customerName}'s order was changed elsewhere`, { description: 'Reloading the orders.' })
        return
      }
      if (snapshot) {
        queryClient.setQueryData(ordersKey, (list: BaristaOrder[] = []) =>
          list.some(({ id }) => id === snapshot.id) ? list : upsertOrder(list, snapshot),
        )
      }
      toast.error(`Could not complete ${order.customerName}'s order`, { description: error.message })
    },
  })
  const start = useMutation({
    mutationKey: startedKey,
    mutationFn: async ({ id, version }: BaristaOrder) => startedSchema.parse(
      await apiFetch<unknown>(baristaBaseAddress, 'orders/started', { method: 'POST', body: { orderId: id, version } })),
    onSuccess: ({ version }, order) => {
      const started = { ...order, version, preparationStartedAt: new Date().toISOString() }
      changesDuringFetch.current?.set(order.id, started)
      // Only update a ticket that is still shown; a completed one must not come back.
      queryClient.setQueryData(ordersKey, (list: BaristaOrder[] = []) =>
        list.some(({ id }) => id === order.id) ? upsertOrder(list, started) : list)
    },
    onError: (error, order) => {
      if (isVersionConflict(error)) {
        void queryClient.invalidateQueries({ queryKey: ordersKey })
        toast.error(`${order.customerName}'s order was changed elsewhere`, { description: 'Reloading the orders.' })
        return
      }
      toast.error(`Could not start ${order.customerName}'s order`, { description: error.message })
    },
  })
  // A pending start or complete on a ticket disables both of its buttons.
  const pendingOrderIds = [
    ...useMutationState({ filters: { mutationKey: preparedKey, status: 'pending' }, select: pendingOrderId }),
    ...useMutationState({ filters: { mutationKey: startedKey, status: 'pending' }, select: pendingOrderId }),
  ]

  const { label, dot } = liveStatus[connection]
  const tickets = orders.data ?? []

  return (
    <>
      <PageHeader title={title} description={description} actions={
        <div className="flex items-center gap-2">
          <div role="status">
            <Tooltip>
              <TooltipTrigger asChild>
                <button type="button" className="inline-flex h-7 cursor-help items-center gap-2 rounded-full border bg-card px-3 text-xs font-medium focus-visible:outline-2 focus-visible:outline-ring">
                  <span aria-hidden className={`size-2 rounded-full ${dot}`} />
                  {label}
                </button>
              </TooltipTrigger>
              <TooltipContent sideOffset={6}>New orders arrive in real time while connected.</TooltipContent>
            </Tooltip>
          </div>
          <Badge variant="secondary" className="h-7 rounded-full px-3 tabular-nums">{tickets.length} open</Badge>
        </div>
      } />
      {orders.isError && (
        <Empty role="alert" className="min-h-48 border bg-card">
          <EmptyHeader>
            <EmptyMedia variant="icon"><CircleAlert /></EmptyMedia>
            <EmptyTitle>Could not load orders</EmptyTitle>
            <EmptyDescription>{orders.error.message}</EmptyDescription>
          </EmptyHeader>
          <EmptyContent>
            <Button variant="outline" onClick={() => void orders.refetch()} disabled={orders.isFetching}>
              <RotateCw aria-hidden /> Retry
            </Button>
          </EmptyContent>
        </Empty>
      )}
      {orders.isPending && (
        <div className={ticketGrid} role="status" aria-label="Loading orders">
          {[0, 1, 2, 3].map((index) => (
            <Card key={index} aria-hidden>
              <CardHeader className="flex items-center gap-3">
                <Skeleton className="size-10 rounded-full" />
                <div className="grid gap-2">
                  <Skeleton className="h-4 w-24" />
                  <Skeleton className="h-3 w-16" />
                </div>
              </CardHeader>
              <CardContent className="grid gap-2">
                <Skeleton className="h-4 w-3/4" />
                <Skeleton className="h-4 w-1/2" />
              </CardContent>
              <CardFooter><Skeleton className="h-10 w-full" /></CardFooter>
            </Card>
          ))}
        </div>
      )}
      {orders.isSuccess && tickets.length === 0 && (
        <Empty className="min-h-64 border bg-card">
          <EmptyHeader>
            <EmptyMedia variant="icon"><Coffee /></EmptyMedia>
            <EmptyTitle>No open orders</EmptyTitle>
            <EmptyDescription>New orders appear here automatically.</EmptyDescription>
          </EmptyHeader>
        </Empty>
      )}
      {tickets.length > 0 && (
        <section aria-label="Open orders" className={ticketGrid}>
          {tickets.map((order) => (
            <OrderTicket key={order.id} order={order} now={now}
              pending={pendingOrderIds.includes(order.id)}
              onStart={() => start.mutate(order)} onComplete={() => complete.mutate(order)} />
          ))}
        </section>
      )}
    </>
  )
}

function pendingOrderId({ state: { variables } }: Mutation<unknown, Error, unknown, unknown>) {
  return variables && typeof variables === 'object' && 'id' in variables ? variables.id : undefined
}
