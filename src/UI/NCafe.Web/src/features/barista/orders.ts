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

/**
 * One orders GET: its send ordinal and the ledger clock when it was sent. Every GET sent with nothing cached uses ordinal
 * 1 and is not recorded at send, but a second one is sent only after the first was cancelled (TanStack otherwise reuses
 * the GET in flight), so at most one of them can be stored. A GET sent once anything is cached is recorded at send and
 * gets 2 or more. So no two GETs that can be stored share an ordinal (see keepNewest).
 */
export type SentGet = { sent: number; since: number }

/** One GET of Barista's open orders: the list, its send ordinal and the ledger clock when it was sent. */
export type FetchedOrders = SentGet & { orders: BaristaOrder[] }

/**
 * The orders GETs this cache entry sent. `sent`/`since` describe the newest GET sent, whether it is in flight, stored or
 * failed; `failed` is the newest-sent GET that failed. It lives as long as the ledger, so a remount or a hot reload of
 * the page sees every GET sent before it. keepNewest only ever raises it.
 */
export type GetLog = SentGet & { failed: { sent: number; message: string } | null }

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
  gets: GetLog
}

export const noOrders: OrdersData = {
  fetched: null,
  ledger: { clock: 0, announced: {}, started: {}, completed: {}, canceled: {}, conflicted: {} },
  listed: {},
  gets: { sent: 0, since: 0, failed: null },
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

/**
 * The next GET: one ordinal above every GET this cache entry recorded, covering the ledger clock as it is now. With
 * something cached it is at least 2, above every GET sent with nothing cached (those use 1).
 */
export function nextGet(data: OrdersData | undefined): SentGet {
  if (!data) return { sent: 1, since: 0 }
  return { sent: Math.max(data.gets.sent, 1) + 1, since: data.ledger.clock }
}

/** Records that `get` was sent. Idempotent: recording it again, or an older send, changes nothing. */
export function recordSentGet(data: OrdersData, get: SentGet): OrdersData {
  return { ...data, gets: mergeGets(data.gets, { ...get, failed: null }) }
}

/** Records that `get` failed. It also counts as sent, so a failure written to an entry that held no log yet starts one. */
export function recordFailedGet(data: OrdersData, get: SentGet, message: string): OrdersData {
  return { ...data, gets: mergeGets(data.gets, { ...get, failed: { sent: get.sent, message } }) }
}

/** A GET's result as the query stores it: the list and its send record; no ledger and no listed ids of its own. */
export function fetchResult(orders: BaristaOrder[], get: SentGet): OrdersData {
  return { fetched: { orders, ...get }, ledger: noOrders.ledger, listed: {}, gets: { ...get, failed: null } }
}

/**
 * The query's structuralSharing rule: the later-sent fetched list, the ledger with the higher clock, every order any GET
 * listed, and the GET log merged upward (the higher `sent` and `since`, and the later-sent failure).
 */
export function keepNewest(current: OrdersData = noOrders, incoming: OrdersData): OrdersData {
  // TanStack can store an older GET after a newer one, so the later-sent list wins. Ordinals come from the cache entry's
  // GET log; among stored GETs a tie is the same GET written again by setQueryData.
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
  const gets = mergeGets(current.gets, incoming.gets)
  return { fetched, ledger, listed, gets }
}

function mergeGets(current: GetLog, incoming: GetLog): GetLog {
  const failed = !incoming.failed || (current.failed && current.failed.sent >= incoming.failed.sent)
    ? current.failed
    : incoming.failed
  return { sent: Math.max(current.sent, incoming.sent), since: Math.max(current.since, incoming.since), failed }
}

/**
 * The message of the newest-sent GET that failed, while no list sent after it is stored. Hub messages and this page's
 * own writes mark the query successful, so the load alert follows the GETs themselves.
 */
export function failedLoad(data: OrdersData | undefined): string | undefined {
  const failed = data?.gets.failed
  return failed && failed.sent > (data.fetched?.sent ?? 0) ? failed.message : undefined
}

/** The clock of the newest version conflict still waiting for a GET sent after it, if any. */
export function latestUnresolvedConflict(data: OrdersData | undefined): number | undefined {
  if (!data) return undefined
  const waiting = Object.values(data.ledger.conflicted).map(({ at }) => at).filter((at) => isAwaitingReload(data, at))
  return waiting.length > 0 ? Math.max(...waiting) : undefined
}

/**
 * The clock of the newest unresolved conflict that still needs its automatic reload: no GET was sent after it. A GET
 * sent after it that is in flight, paused after it ran, or failed counts, so each conflict gets one reload. Undefined
 * when there is none. A clock, not a flag: the page's effect depends on it, and a new conflict must change it.
 */
export function conflictAwaitingReload(data: OrdersData | undefined): number | undefined {
  if (!data) return undefined
  const conflict = latestUnresolvedConflict(data)
  return conflict !== undefined && conflict > data.gets.since ? conflict : undefined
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
