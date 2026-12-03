import { useEffect, useMemo, useState } from 'react'
import {
  focusManager, replaceEqualDeep, useMutation, useMutationState, useQuery, useQueryClient,
} from '@tanstack/react-query'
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
import { pendingOrderId } from '@/lib/order-mutations'
import { stations } from '@/lib/stations'
import { OrderTicket } from './order-ticket'
import {
  announceOrder, conflictAwaitingReload, failedLoad, fetchResult, isNewTicket, keepNewest, latestUnresolvedConflict, nextGet,
  noOrders, openOrders, ordersReconcileInterval, ordersSchema, recordAnnouncedCompletion, recordCancellation, recordCompletion,
  recordConflict, recordFailedCompletion, recordFailedGet, recordSentGet, recordStart, startedSchema, type BaristaOrder,
  type OrdersData,
} from './orders'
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

  useEffect(() => {
    const timer = setInterval(() => setNow(new Date()), 30_000)
    return () => clearInterval(timer)
  }, [])

  const orders = useQuery({
    queryKey: ordersKey,
    queryFn: async ({ client, signal }): Promise<OrdersData> => {
      // Read before the request is sent: a ledger change after this point may be newer than the response.
      const cached = client.getQueryData<OrdersData>(ordersKey)
      const get = nextGet(cached)
      // Kept with the cache entry, so a remount, a hot reload and the conflict reload see this GET while it is in flight
      // and after it fails. With nothing cached the write would end the query's pending state, so that GET goes
      // unrecorded with ordinal 1 (nextGet). Only one such GET can be stored, since another is sent only after it was
      // cancelled, and a GET sent once something is cached gets 2 or more, outranking it whichever is stored last.
      if (cached) client.setQueryData<OrdersData>(ordersKey, (data = noOrders) => recordSentGet(data, get))
      let list: BaristaOrder[]
      try {
        list = ordersSchema.parse(await apiFetch<unknown>(baristaBaseAddress, 'orders', { signal }))
      } catch (error) {
        // A cancelled GET was replaced by another, which decides.
        if (!signal.aborted) {
          const message = error instanceof Error ? error.message : String(error)
          client.setQueryData<OrdersData>(ordersKey, (data = noOrders) => recordFailedGet(data, get, message))
        }
        throw error
      }
      // A fetch carries no ledger and no listed ids of its own; keepNewest merges it, and its send, into the cached value.
      return fetchResult(list, get)
    },
    // The next reconcile tick is the retry, as on Cashier and Pickup: a failing server gets one GET per interval, never a toast.
    retry: false,
    // Runs on every write to this query, fetch results and setQueryData alike. The cache only ever holds OrdersData
    // built by this queryFn or the orders.ts functions.
    structuralSharing: (oldData, newData) =>
      replaceEqualDeep(oldData, keepNewest(oldData as OrdersData | undefined, newData as OrdersData)),
  })
  const shown = useMemo(() => openOrders(orders.data), [orders.data])

  function record(update: (data: OrdersData) => OrdersData) {
    queryClient.setQueryData<OrdersData>(ordersKey, (data = noOrders) => update(data))
  }

  // The reload itself is the effect below, so a GET in flight is not cancelled: it settles first, and the next GET's
  // `since` covers the conflict.
  function reloadAfterConflict(order: BaristaOrder) {
    record((data) => recordConflict(data, order))
    toast.error(`${order.customerName}'s order was changed elsewhere`, { description: 'Reloading the orders.' })
  }

  // Applies a hub message and writes only a change, so a repeated message neither toasts nor touches the query's state.
  // Returns the data before the change, or undefined when nothing changed.
  function learn(update: (data: OrdersData) => OrdersData): OrdersData | undefined {
    const data = queryClient.getQueryData<OrdersData>(ordersKey) ?? noOrders
    const next = update(data)
    if (next === data) return undefined
    queryClient.setQueryData(ordersKey, next)
    return data
  }

  const connection = useOrderHub(baristaBaseAddress, {
    onOrder(order) {
      const before = learn((data) => announceOrder(data, order))
      // A newer copy of a ticket already on the board (a redelivered announcement, now started) is not news.
      if (before && isNewTicket(before, order)) {
        toast.info(order.remake > 0 ? `Remake · ${order.customerName}` : `New order · ${order.customerName}`)
      }
    },
    // No toast for a Start or Complete from the hub: the Preparing badge, or the ticket leaving, is the news, and the
    // completing tab already says "ready" (its hub message can arrive before its own response).
    onStarted(order) {
      learn((data) => announceOrder(data, order))
    },
    onCompleted(completed) {
      learn((data) => recordAnnouncedCompletion(data, completed))
    },
    onCanceled(id) {
      const before = learn((data) => recordCancellation(data, id))
      const order = before && openOrders(before).find((order) => order.id === id)
      if (order) toast.warning(`${order.customerName}'s order was canceled`, { description: 'Stop preparing it.' })
    },
    onReconnected() {
      // Whatever GET is in flight was sent before the connection came back. A refetch would cancel it only if the query
      // had data, and reuse the first GET otherwise, so cancel it here: the reload is always sent after the reconnect.
      void queryClient.cancelQueries({ queryKey: ordersKey }, { silent: true })
      void queryClient.invalidateQueries({ queryKey: ordersKey })
    },
  })

  const complete = useMutation({
    mutationKey: preparedKey,
    mutationFn: ({ id, version }: BaristaOrder) =>
      apiFetch<void>(baristaBaseAddress, 'orders/prepared', { method: 'POST', body: { orderId: id, version } }),
    onSuccess: (_data, order) => {
      record((data) => recordCompletion(data, order))
      const { ledger } = queryClient.getQueryData<OrdersData>(ordersKey) ?? noOrders
      if (!Object.hasOwn(ledger.canceled, order.id)) {
        toast.success(`${order.customerName}'s order is ready`)
      }
    },
    onError: (error, order) => {
      if (isVersionConflict(error)) {
        reloadAfterConflict(order)
        return
      }
      record((data) => recordFailedCompletion(data, order))
      toast.error(`Could not complete ${order.customerName}'s order`, { description: error.message })
    },
  })
  const start = useMutation({
    mutationKey: startedKey,
    mutationFn: async ({ id, version }: BaristaOrder) => startedSchema.parse(
      await apiFetch<unknown>(baristaBaseAddress, 'orders/started', { method: 'POST', body: { orderId: id, version } })),
    onSuccess: ({ version }, order) => {
      record((data) => recordStart(data, { ...order, version, preparationStartedAt: new Date().toISOString() }))
    },
    onError: (error, order) => {
      if (isVersionConflict(error)) {
        reloadAfterConflict(order)
        return
      }
      toast.error(`Could not start ${order.customerName}'s order`, { description: error.message })
    },
  })
  // A ticket being completed is not shown; a ticket being started keeps both of its buttons disabled.
  const completingIds = useMutationState({ filters: { mutationKey: preparedKey, status: 'pending' }, select: pendingOrderId })
  const startingIds = useMutationState({ filters: { mutationKey: startedKey, status: 'pending' }, select: pendingOrderId })
  const tickets = shown.filter(({ id }) => !completingIds.includes(id))
  const loadError = failedLoad(orders.data)
  const unresolvedConflict = latestUnresolvedConflict(orders.data)
  const outOfDate = unresolvedConflict !== undefined && orders.fetchStatus !== 'fetching'
  const awaitingReload = conflictAwaitingReload(orders.data)
  const { refetch, fetchStatus } = orders

  // Its own clock: TanStack restarts refetchInterval on every cache write, so hub messages and this page's own writes
  // would keep postponing it. cancelRefetch: false, because refetch() would otherwise cancel a GET in flight and send
  // another; a tick while a GET is in flight reuses that GET. A hidden tab skips ticks and reloads when it is shown.
  useEffect(() => {
    const timer = setInterval(() => {
      if (focusManager.isFocused()) void refetch({ cancelRefetch: false })
    }, ordersReconcileInterval)
    return () => clearInterval(timer)
  }, [refetch])

  // A conflict gets one automatic reload, sent once nothing is fetching: the queryFn records the clock each GET covers
  // with the cache entry, so neither a remount nor a failed GET sends another. If it fails, the next reconcile tick or
  // the alert's Retry follows. A paused GET runs its queryFn, and records itself, when the network returns.
  // Depends on the conflict's clock, not on whether one is waiting: a reload's store and a newer conflict can land in
  // one render, and only the clock changes between them.
  useEffect(() => {
    if (awaitingReload === undefined || fetchStatus !== 'idle') return
    void refetch({ cancelRefetch: false })
  }, [awaitingReload, fetchStatus, refetch])

  const { label, dot } = liveStatus[connection]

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
      {(loadError !== undefined || outOfDate) && (
        <Empty role="alert" className="min-h-48 border bg-card">
          <EmptyHeader>
            <EmptyMedia variant="icon"><CircleAlert /></EmptyMedia>
            <EmptyTitle>{loadError !== undefined ? 'Could not load orders' : 'Orders may be out of date'}</EmptyTitle>
            <EmptyDescription>{loadError ?? 'An order was changed elsewhere.'}</EmptyDescription>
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
      {/* Not isSuccess: the queryFn's send write marks the query successful while a GET is in flight, even one that fails. */}
      {!orders.isPending && loadError === undefined && tickets.length === 0 && (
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
              pending={startingIds.includes(order.id)}
              onStart={() => start.mutate(order)} onComplete={() => complete.mutate(order)} />
          ))}
        </section>
      )}
    </>
  )
}
