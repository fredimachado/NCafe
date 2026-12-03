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
export const hubCanceledSchema = z.object({ id: z.string() })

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

/** One GET of Barista's open orders, the ledger clock when it was sent, and its send ordinal (strictly increasing). */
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
  /** Orders the hub said were canceled. Cancel is final, so no copy of them is shown again. */
  canceled: Record<string, true>
  /** Orders whose write was refused as stale, with the clock at the refusal. */
  conflicted: Record<string, number>
}

export type OrdersData = {
  fetched: FetchedOrders | null
  ledger: Ledger
  /**
   * Every order any stored GET listed, for the cache entry's life, as the highest-version copy any of them showed. Two
   * GETs can read the projection on either side of a write, so the one that decides the list can hold an older copy.
   */
  listed: Record<string, BaristaOrder>
}

export const noOrders: OrdersData = {
  fetched: null,
  ledger: { clock: 0, announced: {}, started: {}, completed: {}, canceled: {}, conflicted: {} },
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
  const known = [listed, ledger.announced, ledger.started, ledger.completed, ledger.canceled, ledger.conflicted]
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

export function recordCancellation(data: OrdersData, id: string): OrdersData {
  if (Object.hasOwn(data.ledger.canceled, id)) return data
  return change(data, (l) => ({ canceled: { ...l.canceled, [id]: true } }))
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

/** The query's structuralSharing rule: the later-sent fetched list, the ledger with the higher clock, and every order any GET listed. */
export function keepNewest(current: OrdersData = noOrders, incoming: OrdersData): OrdersData {
  // TanStack can store an older GET after a newer one, so the later-sent list wins. Send ordinals are unique, so a tie
  // is the same GET written again by setQueryData.
  const fetched = !current.fetched || (incoming.fetched && incoming.fetched.sent >= current.fetched.sent)
    ? incoming.fetched
    : current.fetched
  // A GET result carries an empty ledger, so a change made after the GET was sent has the higher clock and survives.
  const ledger = incoming.ledger.clock >= current.ledger.clock ? incoming.ledger : current.ledger
  // Every GET's orders count as listed, including a GET stored too late to replace the list.
  const listed = { ...current.listed }
  for (const order of [...Object.values(incoming.listed), ...(incoming.fetched?.orders ?? [])]) {
    listed[order.id] = newest(listed[order.id], order)
  }
  return { fetched, ledger, listed }
}

/** The clock of the newest version conflict still waiting for a GET sent after it, if any. */
export function latestUnresolvedConflict(data: OrdersData | undefined): number | undefined {
  if (!data) return undefined
  const waiting = Object.values(data.ledger.conflicted).filter((at) => isAwaitingReload(data, at))
  return waiting.length > 0 ? Math.max(...waiting) : undefined
}

/** The tickets to show, oldest first. */
export function openOrders(data: OrdersData | undefined): BaristaOrder[] {
  if (!data) return []
  const { fetched, ledger, listed } = data
  // The fetched list decides which orders are open; a copy another stored GET showed can only make one newer.
  const shown = new Map(fetched?.orders.map((order) => [order.id, newest(order, listed[order.id])]))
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
    .filter(({ id }) => !ledger.completed[id] && !Object.hasOwn(ledger.canceled, id))
    .filter(({ id }) => !(Object.hasOwn(ledger.conflicted, id) && isAwaitingReload(data, ledger.conflicted[id])))
    .sort((a, b) => Date.parse(a.orderPlacedAt) - Date.parse(b.orderPlacedAt))
}

function isAwaitingReload({ fetched }: OrdersData, conflictAt: number) {
  return !fetched || fetched.since < conflictAt
}

// The higher version wins; on a tie the copy already held (in openOrders, the fetched one with the server's start time).
function newest(held: BaristaOrder | undefined, other: BaristaOrder) {
  return held && held.version >= other.version ? held : other
}
