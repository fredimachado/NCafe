import { z } from 'zod'

const orderIdentity = z.object({
  id: z.string(),
  orderPlacedAt: z.iso.datetime({ offset: true }),
  version: z.number().int().nonnegative(),
  remake: z.number().int().nonnegative(),
  // GETs and hub copies both carry it: null until the ticket is started.
  preparationStartedAt: z.iso.datetime({ offset: true }).nullable(),
})
const items = z.array(z.object({ name: z.string(), quantity: z.number() }))

export const ordersSchema = z.array(orderIdentity.extend({ customerName: z.string(), items }))
export type BaristaOrder = z.infer<typeof ordersSchema>[number]

/** The hub's copy of an open ticket: ReceiveOrder (a placement, a reopened ticket, a redelivery) and OrderStarted. */
export const hubOrderSchema = orderIdentity.extend({ customer: z.string(), orderItems: items })
export type HubOrder = z.infer<typeof hubOrderSchema>
export const hubCanceledSchema = z.object({ id: z.string() })
/** OrderCompleted: `version` is the revision OrderPrepared was stored at. */
export const hubCompletedSchema = z.object({ id: z.string(), version: z.number().int().nonnegative() })
export type HubCompleted = z.infer<typeof hubCompletedSchema>

export function fromHubOrder(order: HubOrder): BaristaOrder {
  return {
    id: order.id,
    customerName: order.customer,
    items: order.orderItems,
    orderPlacedAt: order.orderPlacedAt,
    version: order.version,
    remake: order.remake,
    preparationStartedAt: order.preparationStartedAt,
  }
}

export const startedSchema = z.object({ version: z.number().int().nonnegative() })

/** How often an open, visible Barista board re-reads GET /orders: the backstop for hub messages it missed. */
export const ordersReconcileInterval = 10_000

/** One GET of Barista's open orders, the ledger clock when it was sent, and its send ordinal (strictly increasing). */
export type FetchedOrders = { orders: BaristaOrder[]; since: number; sent: number }

/**
 * What this page learned on its own, which a GET can be too old to show. Lives in the orders query's cache entry, so it
 * lasts exactly as long as the fetched list it corrects. Every change increases `clock`; clock 0 means empty.
 */
export type Ledger = {
  clock: number
  /**
   * The newest copy of each open order the hub sent (a placement, a reopened ticket, a redelivered announcement or a
   * start), with the clock when it arrived.
   */
  announced: Record<string, { order: BaristaOrder; at: number }>
  /** This page's confirmed starts: a newer copy of a ticket that is shown, never a reason to show one. */
  started: Record<string, BaristaOrder>
  /**
   * The highest revision a completion wrote, this page's own or one the hub announced: no copy at or below it is shown.
   * A remake reopens the ticket above that revision, so a higher copy is shown again.
   */
  completed: Record<string, number>
  /** Orders the hub said were canceled. Cancel is final, so no copy of them is shown again. */
  canceled: Record<string, true>
  /** Orders whose write was refused as stale: the clock at the refusal and the version the refused write sent. */
  conflicted: Record<string, { at: number; through: number }>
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

function completedThrough(ledger: Ledger, id: string) {
  return Object.hasOwn(ledger.completed, id) ? ledger.completed[id] : -1
}

/** Records an order copy from the hub. Returns `data` itself when the page already knows that copy (no toast then). */
export function announceOrder(data: OrdersData, order: BaristaOrder): OrdersData {
  const { listed, ledger } = data
  if (Object.hasOwn(ledger.canceled, order.id)) return data
  // A copy the page holds at this version or later makes this one late or repeated. A remake is a higher version.
  const held = [listed[order.id], ledger.announced[order.id]?.order, ledger.started[order.id]]
  if (held.some((copy) => copy && copy.version >= order.version)) return data
  if (completedThrough(ledger, order.id) >= order.version) return data
  return change(data, (l, clock) => ({ announced: { ...l.announced, [order.id]: { order, at: clock } } }))
}

/** Records a confirmed start; ignored unless its version is higher than a start already recorded for the id. */
export function recordStart(data: OrdersData, started: BaristaOrder): OrdersData {
  const mine = data.ledger.started[started.id]
  if (mine && mine.version >= started.version) return data
  return change(data, (l) => ({ started: { ...l.started, [started.id]: started } }))
}

function completeThrough(data: OrdersData, id: string, through: number) {
  return change(data, (l) => ({ completed: { ...l.completed, [id]: Math.max(completedThrough(l, id), through) } }))
}

/** Records a confirmed completion of `order`, the copy whose version the page sent. */
export function recordCompletion(data: OrdersData, order: BaristaOrder): OrdersData {
  // CompleteOrder appends one event (OrderPrepared), so the completion's revision is the version sent plus one.
  return completeThrough(data, order.id, order.version + 1)
}

/**
 * Records a completion the hub announced, at `version` (the revision OrderPrepared was stored at). Returns `data`
 * itself when the page already holds that completion or a later one.
 */
export function recordAnnouncedCompletion(data: OrdersData, { id, version }: HubCompleted): OrdersData {
  return completedThrough(data.ledger, id) >= version ? data : completeThrough(data, id, version)
}

/** Whether an announced copy is news worth a toast: the page holds no copy of that order at its remake or a later one. */
export function isNewTicket({ listed, ledger }: OrdersData, order: BaristaOrder): boolean {
  const held = [listed[order.id], ledger.announced[order.id]?.order, ledger.started[order.id]]
  return !held.some((copy) => copy && copy.remake >= order.remake)
}

export function recordCancellation(data: OrdersData, id: string): OrdersData {
  if (Object.hasOwn(data.ledger.canceled, id)) return data
  return change(data, (l) => ({ canceled: { ...l.canceled, [id]: true } }))
}

/** Records that a write of `order`, the copy whose version the page sent, was refused as stale. */
export function recordConflict(data: OrdersData, order: BaristaOrder): OrdersData {
  return change(data, (l, clock) => ({ conflicted: { ...l.conflicted, [order.id]: { at: clock, through: order.version } } }))
}

/**
 * A Complete of `attempted`, the copy whose version the page sent, failed without a conflict: re-stamps the order's
 * announcement so a GET sent before now cannot hide it, but only when the announced copy is that preparation
 * (version at or below the one sent). A later copy (a remake) keeps the clock it arrived with.
 */
export function recordFailedCompletion(data: OrdersData, attempted: BaristaOrder): OrdersData {
  const mine = data.ledger.announced[attempted.id]
  if (!mine || mine.order.version > attempted.version) return data
  return change(data, (l, clock) => ({ announced: { ...l.announced, [attempted.id]: { ...mine, at: clock } } }))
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
  const waiting = Object.values(data.ledger.conflicted).map(({ at }) => at).filter((at) => isAwaitingReload(data, at))
  return waiting.length > 0 ? Math.max(...waiting) : undefined
}

/** The tickets to show, oldest first. */
export function openOrders(data: OrdersData | undefined): BaristaOrder[] {
  if (!data) return []
  const { fetched, ledger, listed } = data
  // The fetched list decides which orders are open; a copy another stored GET showed can only make one newer.
  const shown = new Map(fetched?.orders.map((order) => [order.id, newest(order, listed[order.id])]))
  for (const { order, at } of Object.values(ledger.announced)) {
    const fetchedCopy = shown.get(order.id)
    if (fetchedCopy) {
      shown.set(order.id, newest(fetchedCopy, order))
      continue
    }
    // A GET saw this copy or a newer one and a later GET left it out, or a GET sent after the announcement lacks it.
    if ((listed[order.id]?.version ?? -1) >= order.version || (fetched && at <= fetched.since)) continue
    shown.set(order.id, order)
  }
  for (const order of Object.values(ledger.started)) {
    const current = shown.get(order.id)
    if (current) shown.set(order.id, newest(current, order))
  }
  return [...shown.values()]
    .filter(({ id, version }) => version > completedThrough(ledger, id) && !Object.hasOwn(ledger.canceled, id))
    .filter((order) => !isHiddenByConflict(data, order))
    .sort((a, b) => Date.parse(a.orderPlacedAt) - Date.parse(b.orderPlacedAt))
}

// Until its reload, a conflict hides the refused copy and older ones; a copy the page holds above it (a remake) is newer.
function isHiddenByConflict(data: OrdersData, { id, version }: BaristaOrder) {
  if (!Object.hasOwn(data.ledger.conflicted, id)) return false
  const { at, through } = data.ledger.conflicted[id]
  return version <= through && isAwaitingReload(data, at)
}

function isAwaitingReload({ fetched }: OrdersData, conflictAt: number) {
  return !fetched || fetched.since < conflictAt
}

// The higher version wins; on a tie the copy already held (in openOrders, the fetched one with the server's start time).
function newest(held: BaristaOrder | undefined, other: BaristaOrder) {
  return held && held.version >= other.version ? held : other
}
