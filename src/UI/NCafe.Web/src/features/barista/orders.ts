import { z } from 'zod'

const orderIdentity = z.object({
  id: z.string(),
  orderPlacedAt: z.iso.datetime({ offset: true }),
  version: z.number().int().nonnegative(),
})
const items = z.array(z.object({ name: z.string(), quantity: z.number() }))

export const ordersSchema = z.array(orderIdentity.extend({
  customerName: z.string(),
  items,
  preparationStartedAt: z.iso.datetime({ offset: true }).nullable(),
}))
export type BaristaOrder = z.infer<typeof ordersSchema>[number]

export const hubOrderSchema = orderIdentity.extend({
  customer: z.string(),
  orderItems: items,
})
export type HubOrder = z.infer<typeof hubOrderSchema>

export function fromHubOrder(order: HubOrder): BaristaOrder {
  return {
    id: order.id,
    customerName: order.customer,
    items: order.orderItems,
    orderPlacedAt: order.orderPlacedAt,
    version: order.version,
    // The hub announces new orders only, and a new order is never started.
    preparationStartedAt: null,
  }
}

export const startedSchema = z.object({ version: z.number().int().nonnegative() })

// A GET can read Barista's projection before it applied a write this screen already saw confirmed (a Start). Per
// ticket, keep the local copy when its version is higher; otherwise take the fetched copy, which carries the server's
// start time. Fetched-only orders are kept; nothing is added from `current`.
export function keepNewerVersions(fetched: BaristaOrder[], current: BaristaOrder[]): BaristaOrder[] {
  const local = new Map(current.map((order) => [order.id, order]))
  return fetched.map((order) => {
    const mine = local.get(order.id)
    return mine && mine.version > order.version ? mine : order
  })
}

// A hub announcement or an in-flight change can be older than the copy we hold, so the
// higher version wins: a late placement must not turn a started ticket back into a new one.
export function upsertOrder(list: BaristaOrder[], order: BaristaOrder): BaristaOrder[] {
  const current = list.find((o) => o.id === order.id)
  if (current && current.version > order.version) return list
  return [...removeOrder(list, order.id), order].sort(
    (a, b) => Date.parse(a.orderPlacedAt) - Date.parse(b.orderPlacedAt),
  )
}

export function removeOrder(list: BaristaOrder[], id: string): BaristaOrder[] {
  return list.filter((order) => order.id !== id)
}

/** One GET of Barista's open orders, the ledger clock when it was sent, and its send time (performance.now()). */
export type FetchedOrders = { orders: BaristaOrder[]; since: number; sent: number }

/**
 * What this page learned on its own, which a GET can be too old to show. Lives in the orders query's cache entry, so it
 * lasts exactly as long as the fetched list it corrects. Every change increases `clock`; clock 0 means empty.
 */
export type Ledger = {
  clock: number
  /** New orders the hub announced, with the clock when each arrived. */
  announced: Record<string, { order: BaristaOrder; at: number }>
  /** This page's confirmed starts: a newer copy of a ticket that is shown, never a reason to show one. */
  started: Record<string, BaristaOrder>
  /** Orders this page completed. Completion is final, so no copy of them is shown again. */
  completed: Record<string, true>
  /** Orders whose write was refused as stale, with the clock at the refusal. */
  conflicted: Record<string, number>
}

export type OrdersData = {
  fetched: FetchedOrders | null
  ledger: Ledger
  /** Every order id any stored GET listed, for the cache entry's life. */
  listed: Record<string, true>
}

export const noOrders: OrdersData = {
  fetched: null,
  ledger: { clock: 0, announced: {}, started: {}, completed: {}, conflicted: {} },
  listed: {},
}

function change(data: OrdersData, edit: (ledger: Ledger, clock: number) => Partial<Omit<Ledger, 'clock'>>): OrdersData {
  const clock = data.ledger.clock + 1
  return { ...data, ledger: { ...data.ledger, ...edit(data.ledger, clock), clock } }
}

/** Records a new order from the hub. Returns `data` itself when the page already knows the id (no toast then). */
export function announceOrder(data: OrdersData, order: BaristaOrder): OrdersData {
  const { listed, ledger } = data
  // A placement is announced once, so an id the page already knows makes this a late or repeated copy.
  const known = [listed, ledger.announced, ledger.started, ledger.completed, ledger.conflicted]
    .some((ids) => Object.hasOwn(ids, order.id))
  if (known) return data
  return change(data, (l, clock) => ({ announced: { ...l.announced, [order.id]: { order, at: clock } } }))
}

/** Records a confirmed start; ignored unless its version is higher than a start already recorded for the id. */
export function recordStart(data: OrdersData, started: BaristaOrder): OrdersData {
  const mine = data.ledger.started[started.id]
  if (mine && mine.version >= started.version) return data
  return change(data, (l) => ({ started: { ...l.started, [started.id]: started } }))
}

export function recordCompletion(data: OrdersData, id: string): OrdersData {
  return change(data, (l) => ({ completed: { ...l.completed, [id]: true } }))
}

export function recordConflict(data: OrdersData, id: string): OrdersData {
  return change(data, (l, clock) => ({ conflicted: { ...l.conflicted, [id]: clock } }))
}

/** A Complete failed without a conflict: re-stamps the order's announcement, if any, so a GET sent before now cannot hide it. */
export function recordFailedCompletion(data: OrdersData, id: string): OrdersData {
  const mine = data.ledger.announced[id]
  if (!mine) return data
  return change(data, (l, clock) => ({ announced: { ...l.announced, [id]: { ...mine, at: clock } } }))
}

/** The query's structuralSharing rule: the later-sent fetched list, the ledger with the higher clock, and every id any GET listed. */
export function keepNewest(current: OrdersData = noOrders, incoming: OrdersData): OrdersData {
  // TanStack can store an older GET after a newer one, so the later-sent list wins; a tie goes to the later store.
  const fetched = !current.fetched || (incoming.fetched && incoming.fetched.sent >= current.fetched.sent)
    ? incoming.fetched
    : current.fetched
  // A GET result carries an empty ledger, so a change made after the GET was sent has the higher clock and survives.
  const ledger = incoming.ledger.clock >= current.ledger.clock ? incoming.ledger : current.ledger
  // Every GET's ids count as listed, including a GET stored too late to replace the list.
  const listed = {
    ...current.listed,
    ...incoming.listed,
    ...Object.fromEntries((incoming.fetched?.orders ?? []).map(({ id }) => [id, true as const])),
  }
  return { fetched, ledger, listed }
}

/** True while an order refused with a version conflict waits for a GET sent after the refusal. */
export function hasUnresolvedConflict(data: OrdersData | undefined): boolean {
  if (!data) return false
  return Object.values(data.ledger.conflicted).some((at) => isAwaitingReload(data, at))
}

/** The tickets to show, oldest first. */
export function openOrders(data: OrdersData | undefined): BaristaOrder[] {
  if (!data) return []
  const { fetched, ledger, listed } = data
  const shown = new Map(fetched?.orders.map((order) => [order.id, order]))
  for (const { order, at } of Object.values(ledger.announced)) {
    // Once any GET has listed the order, GETs decide whether it is open. A GET sent after the announcement is newer too.
    if (Object.hasOwn(listed, order.id) || (fetched && at <= fetched.since)) continue
    shown.set(order.id, newest(shown.get(order.id), order))
  }
  for (const order of Object.values(ledger.started)) {
    const current = shown.get(order.id)
    if (current) shown.set(order.id, newest(current, order))
  }
  return [...shown.values()]
    .filter(({ id }) => !ledger.completed[id])
    .filter(({ id }) => !(Object.hasOwn(ledger.conflicted, id) && isAwaitingReload(data, ledger.conflicted[id])))
    .sort((a, b) => Date.parse(a.orderPlacedAt) - Date.parse(b.orderPlacedAt))
}

function isAwaitingReload({ fetched }: OrdersData, conflictAt: number) {
  return !fetched || fetched.since < conflictAt
}

// The higher version wins; on a tie the copy already held, which is the fetched one carrying the server's start time.
function newest(held: BaristaOrder | undefined, other: BaristaOrder) {
  return held && held.version >= other.version ? held : other
}
