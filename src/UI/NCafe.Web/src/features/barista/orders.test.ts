import { expect, test } from 'vitest'
import {
  announceOrder, conflictAwaitingReload, failedLoad, fetchResult, fromHubOrder, isNewTicket, keepNewest,
  latestUnresolvedConflict, nextGet, noOrders, openOrders, recordAnnouncedCompletion, recordCancellation, recordCompletion,
  recordConflict, recordFailedCompletion, recordFailedGet, recordSentGet, recordStart, type BaristaOrder, type HubOrder,
  type OrdersData,
} from './orders'

const ana: BaristaOrder = {
  id: 'ana-order',
  customerName: 'Ana',
  items: [{ name: 'Latte', quantity: 2 }],
  orderPlacedAt: '2026-12-02T00:00:00Z',
  version: 0,
  remake: 0,
  preparationStartedAt: null,
}

const hubAna: HubOrder = {
  id: ana.id,
  customer: 'Ana',
  orderItems: [{ name: 'Flat white', quantity: 1 }],
  orderPlacedAt: ana.orderPlacedAt,
  version: 2,
  remake: 0,
  preparationStartedAt: null,
}

const anaStarted = { ...ana, version: 1, preparationStartedAt: '2026-12-02T00:05:00Z' }
const benOrder = { ...ana, id: 'ben-order', customerName: 'Ben', orderPlacedAt: '2026-12-02T00:01:00Z' }
const cleoOrder = { ...ana, id: 'cleo-order', customerName: 'Cleo', orderPlacedAt: '2026-12-02T00:02:00Z' }
const deeOrder = { ...ana, id: 'dee-order', customerName: 'Dee', orderPlacedAt: '2026-12-02T00:03:00Z' }

/** Stores a GET result the way the page's query does. */
function store(data: OrdersData | undefined, orders: BaristaOrder[], since: number, sent: number) {
  return keepNewest(data, fetchResult(orders, { since, sent }))
}

test('maps the hub customer and items to the barista order', () => {
  expect(fromHubOrder(hubAna)).toEqual({
    id: hubAna.id,
    customerName: hubAna.customer,
    items: hubAna.orderItems,
    orderPlacedAt: hubAna.orderPlacedAt,
    version: hubAna.version,
    remake: hubAna.remake,
    preparationStartedAt: hubAna.preparationStartedAt,
  })
  expect(fromHubOrder({ ...hubAna, version: 5, remake: 2 })).toMatchObject({ version: 5, remake: 2, preparationStartedAt: null })
})

test('maps the hub start time to the barista order', () => {
  const started = { ...hubAna, version: 3, preparationStartedAt: '2026-12-02T00:05:00Z' }

  expect(fromHubOrder(started)).toMatchObject({ version: 3, preparationStartedAt: '2026-12-02T00:05:00Z' })
})

test('shows fetched orders oldest first', () => {
  expect(openOrders(store(undefined, [benOrder, ana], 0, 1))).toEqual([ana, benOrder])
  expect(openOrders(undefined)).toEqual([])
})

test('shows the started copy when a fetch is older than a start this page made', () => {
  const data = recordStart(store(undefined, [ana], 0, 1), anaStarted)

  expect(openOrders(data)).toEqual([anaStarted])
})

test('shows the fetched copy when its version is equal or higher than the started one', () => {
  const local = { ...ana, version: 1, preparationStartedAt: '2026-12-02T00:05:00.000Z' }
  const fetchedEqual = { ...ana, version: 1, preparationStartedAt: '2026-12-02T00:04:59.123Z' }
  const fetchedHigher = { ...ana, version: 2, preparationStartedAt: '2026-12-02T00:04:59.123Z' }

  expect(openOrders(recordStart(store(undefined, [fetchedEqual], 0, 1), local))).toEqual([fetchedEqual])
  expect(openOrders(recordStart(store(undefined, [fetchedHigher], 0, 1), local))).toEqual([fetchedHigher])
})

test('shows an announced order a fetch lacks only when it arrived after that fetch was sent', () => {
  const announced = announceOrder(noOrders, ana)
  expect(announced.ledger.clock).toBe(1)

  expect(openOrders(store(announced, [benOrder], 1, 1))).toEqual([benOrder])
  expect(openOrders(store(announced, [benOrder], 0, 1))).toEqual([ana, benOrder])
})

test('a start never adds a ticket the fetch no longer lists', () => {
  const started = recordStart(store(undefined, [ana], 0, 1), anaStarted)

  expect(openOrders(store(started, [], 0, 2))).toEqual([])
})

test("never shows a copy at or below the revision this page's completion wrote", () => {
  // Completing the v0 copy appends OrderPrepared at revision 1.
  const completed = recordCompletion(store(undefined, [ana], 0, 1), ana)
  const anaAtCompletion = { ...ana, version: 1 }

  expect(openOrders(completed)).toEqual([])
  expect(openOrders(store(completed, [ana], completed.ledger.clock, 2))).toEqual([])
  expect(openOrders(store(completed, [anaAtCompletion], completed.ledger.clock, 2))).toEqual([])
  expect(openOrders(announceOrder(completed, anaAtCompletion))).toEqual([])
  expect(openOrders(recordStart(completed, anaAtCompletion))).toEqual([])
})

test("shows a remake announced or fetched above this page's completion, with its remake", () => {
  const completed = recordCompletion(store(undefined, [ana], 0, 1), ana)
  const remade = { ...ana, version: 3, remake: 1 }

  expect(openOrders(announceOrder(completed, remade))).toEqual([remade])
  expect(openOrders(store(completed, [remade], completed.ledger.clock, 2))).toEqual([remade])
})

test('a remake announcement never brings back a canceled order', () => {
  const canceled = recordCancellation(store(undefined, [ana], 0, 1), ana.id)

  expect(announceOrder(canceled, { ...ana, version: 3, remake: 1 })).toBe(canceled)
})

test('never shows an order the hub said was canceled, whatever arrives later', () => {
  const canceled = recordCancellation(store(undefined, [ana], 0, 1), ana.id)
  const refetched = store(canceled, [ana], canceled.ledger.clock, 2)

  expect(openOrders(canceled)).toEqual([])
  expect(openOrders(refetched)).toEqual([])
  expect(openOrders(announceOrder(refetched, ana))).toEqual([])
  expect(openOrders(recordStart(refetched, { ...ana, version: 9 }))).toEqual([])
})

test('ignores an announcement of a canceled order', () => {
  const canceled = recordCancellation(noOrders, ana.id)
  expect(announceOrder(canceled, ana)).toBe(canceled)
})

test('ignores an announcement of an order the page already knows', () => {
  const known: Record<string, [OrdersData, BaristaOrder]> = {
    listed: [store(undefined, [ana], 0, 1), ana],
    started: [recordStart(noOrders, anaStarted), ana],
    completed: [recordCompletion(noOrders, ana), ana],
    canceled: [recordCancellation(noOrders, ana.id), ana],
    announced: [announceOrder(noOrders, ana), ana],
    'an older copy than one held': [store(undefined, [{ ...ana, version: 2 }], 0, 1), { ...ana, version: 1 }],
    "a copy at the completion's revision": [recordCompletion(noOrders, ana), { ...ana, version: 1 }],
  }
  for (const [how, [data, copy]] of Object.entries(known)) {
    expect(announceOrder(data, copy), how).toBe(data)
  }

  // A GET listed Ana, then a later GET left her out: she was completed elsewhere, so her late placement is stale.
  const omitted = store(store(undefined, [anaStarted], 0, 1), [], 0, 2)
  expect(announceOrder(omitted, ana)).toBe(omitted)
  expect(openOrders(omitted)).toEqual([])
})

test('a hub start shows the started copy over an older fetched one, and a GET sent after it that lacks the order hides it', () => {
  const started = announceOrder(store(undefined, [ana], 0, 1), anaStarted)

  expect(openOrders(started)).toEqual([anaStarted])
  expect(openOrders(store(started, [ana], 0, 2))).toEqual([anaStarted])
  expect(openOrders(store(started, [], started.ledger.clock, 2))).toEqual([])
})

test('a hub completion hides every copy at or below its revision and shows a remake above it', () => {
  // Another tab completed the started copy (v1): OrderPrepared was stored at revision 2.
  const completed = recordAnnouncedCompletion(store(undefined, [ana], 0, 1), { id: ana.id, version: 2 })
  const sent = completed.ledger.clock

  expect(openOrders(completed)).toEqual([])
  for (const version of [0, 1, 2]) {
    expect(openOrders(store(completed, [{ ...ana, version }], sent, 2)), `v${version} listed`).toEqual([])
    expect(openOrders(announceOrder(completed, { ...ana, version })), `v${version} announced`).toEqual([])
  }
  // This page's own completion of v0, confirmed afterwards, writes a lower revision and must not lower the hub's.
  expect(openOrders(store(recordCompletion(completed, ana), [{ ...ana, version: 2 }], sent, 2))).toEqual([])
  const remade = { ...ana, version: 3, remake: 1 }
  expect(openOrders(announceOrder(completed, remade))).toEqual([remade])
  expect(openOrders(store(completed, [remade], sent, 2))).toEqual([remade])

  expect(recordAnnouncedCompletion(completed, { id: ana.id, version: 2 })).toBe(completed)
  expect(recordAnnouncedCompletion(completed, { id: ana.id, version: 1 })).toBe(completed)
  expect(recordAnnouncedCompletion(recordCompletion(noOrders, anaStarted), { id: ana.id, version: 2 }).ledger.clock).toBe(1)
})

test("a hub completion keeps a ticket hidden when this page's own Complete fails afterwards", () => {
  let data = announceOrder(noOrders, ana)
  data = announceOrder(data, anaStarted)
  data = recordAnnouncedCompletion(data, { id: ana.id, version: 2 })
  data = recordFailedCompletion(data, anaStarted)

  expect(openOrders(data)).toEqual([])
})

test('a new order or a higher remake is news; a newer copy of a held ticket is not', () => {
  const remade = { ...ana, version: 3, remake: 1 }
  const held: Record<string, OrdersData> = {
    listed: store(undefined, [ana], 0, 1),
    announced: announceOrder(noOrders, ana),
    started: recordStart(noOrders, anaStarted),
  }

  expect(isNewTicket(noOrders, ana)).toBe(true)
  for (const [how, data] of Object.entries(held)) {
    expect(isNewTicket(data, benOrder), `${how}: another order`).toBe(true)
    expect(isNewTicket(data, remade), `${how}: a higher remake`).toBe(true)
    expect(isNewTicket(data, { ...anaStarted, version: 2 }), `${how}: a newer copy`).toBe(false)
    expect(isNewTicket(data, ana), `${how}: the same or an older copy`).toBe(false)
  }
  expect(isNewTicket(announceOrder(noOrders, remade), { ...remade, version: 4 })).toBe(false)
})

test('hides an order after a version conflict until a fetch sent after it is stored', () => {
  const conflicted = recordConflict(store(undefined, [ana], 0, 1), ana)
  const clock = conflicted.ledger.clock

  expect(openOrders(store(conflicted, [ana], clock - 1, 2))).toEqual([])
  expect(openOrders(store(conflicted, [anaStarted], clock, 2))).toEqual([anaStarted])
})

test("a stale write's conflict never hides a newer copy the page already holds", () => {
  // Another tab completed Ana; this page still showed v0 and its Start was refused just after the remake arrived.
  const remade = { ...ana, version: 3, remake: 1 }
  const listed = store(undefined, [ana], 0, 1)
  const conflicted = recordConflict(announceOrder(listed, remade), ana)
  const clock = conflicted.ledger.clock

  expect(openOrders(conflicted)).toEqual([remade])
  expect(openOrders(store(conflicted, [ana], clock - 1, 2))).toEqual([remade])
  expect(latestUnresolvedConflict(conflicted)).toBe(clock)

  const withoutRemake = recordConflict(listed, ana)
  expect(openOrders(store(withoutRemake, [ana], withoutRemake.ledger.clock - 1, 2))).toEqual([])
})

test('keeps a ledger change made after the fetch was sent', () => {
  const current = recordStart(recordStart(store(undefined, [ana], 0, 1), anaStarted), { ...ana, version: 2 })
  expect(current.ledger.clock).toBe(2)
  const incoming = fetchResult([benOrder], { since: 0, sent: 2 })

  const stored = keepNewest(current, incoming)
  expect(stored.fetched).toBe(incoming.fetched)
  expect(stored.ledger).toBe(current.ledger)

  const newer: OrdersData = { ...incoming, ledger: { ...current.ledger, clock: 2 } }
  expect(keepNewest(current, newer).ledger).toBe(newer.ledger)
})

test('holds its invariants in every order of announce, start, complete and two GETs', () => {
  const events = ['announce', 'start', 'complete', 'send1', 'store1', 'send2', 'store2']
  const orderings = permutations(events).filter((steps) =>
    steps.indexOf('send1') < steps.indexOf('store1')
    && steps.indexOf('send2') < steps.indexOf('store2')
    && steps.indexOf('send1') < steps.indexOf('send2'))
  expect(orderings).toHaveLength(630)

  for (const steps of orderings) {
    let data = noOrders
    const since = { 1: 0, 2: 0 }
    let completed = false
    let highest = -1
    steps.forEach((step, index) => {
      if (step === 'announce') data = announceOrder(data, ana)
      if (step === 'start') data = recordStart(data, anaStarted)
      if (step === 'complete') {
        // The page completes the copy it shows; a response that lands while none is shown completed the placement.
        data = recordCompletion(data, openOrders(data).find(({ id }) => id === ana.id) ?? ana)
        completed = true
      }
      if (step === 'send1') since[1] = data.ledger.clock
      if (step === 'send2') since[2] = data.ledger.clock
      // Another screen started Ana before GET 1 read the projection, and completed her before GET 2 read it.
      if (step === 'store1') data = store(data, [anaStarted], since[1], 1)
      if (step === 'store2') data = store(data, [], since[2], 2)

      const shown = openOrders(data).find(({ id }) => id === ana.id)
      const story = steps.slice(0, index + 1).join(' → ')
      if (completed) expect(shown, `${story}: a completed order is shown`).toBeUndefined()
      if (shown) {
        expect(shown.version, `${story}: the shown version dropped`).toBeGreaterThanOrEqual(highest)
        highest = shown.version
      }
    })
  }
})

test('holds its invariants in every order of announce, start, cancel and two GETs', () => {
  const events = ['announce', 'start', 'cancel', 'send1', 'store1', 'send2', 'store2']
  const orderings = permutations(events).filter((steps) =>
    steps.indexOf('send1') < steps.indexOf('store1')
    && steps.indexOf('send2') < steps.indexOf('store2')
    && steps.indexOf('send1') < steps.indexOf('send2'))
  expect(orderings).toHaveLength(630)

  for (const steps of orderings) {
    let data = noOrders
    const since = { 1: 0, 2: 0 }
    let canceled = false
    let highest = -1
    steps.forEach((step, index) => {
      if (step === 'announce') {
        const next = announceOrder(data, ana)
        if (canceled) expect(next, 'a canceled order was announced').toBe(data)
        data = next
      }
      if (step === 'start') data = recordStart(data, anaStarted)
      if (step === 'cancel') {
        data = recordCancellation(data, ana.id)
        canceled = true
      }
      if (step === 'send1') since[1] = data.ledger.clock
      if (step === 'send2') since[2] = data.ledger.clock
      // Another screen started Ana before GET 1 read the projection, and canceled her before GET 2 read it.
      if (step === 'store1') data = store(data, [anaStarted], since[1], 1)
      if (step === 'store2') data = store(data, [], since[2], 2)

      const shown = openOrders(data).find(({ id }) => id === ana.id)
      const story = steps.slice(0, index + 1).join(' → ')
      if (canceled) expect(shown, `${story}: a canceled order is shown`).toBeUndefined()
      if (shown) {
        expect(shown.version, `${story}: the shown version dropped`).toBeGreaterThanOrEqual(highest)
        highest = shown.version
      }
    })
  }
})

test('holds its invariants in every order of complete, remake announce, and two GETs', () => {
  const events = ['complete', 'remake', 'send1', 'store1', 'send2', 'store2']
  const orderings = permutations(events).filter((steps) =>
    steps.indexOf('send1') < steps.indexOf('store1')
    && steps.indexOf('send2') < steps.indexOf('store2')
    && steps.indexOf('send1') < steps.indexOf('send2'))
  expect(orderings).toHaveLength(90)
  // The page completes the started copy (v1), which writes revision 2; Cashier's remake then reopens the ticket at v3.
  const remade = { ...anaStarted, version: 3, remake: 1, preparationStartedAt: null }

  for (const steps of orderings) {
    let data = noOrders
    const since = { 1: 0, 2: 0 }
    let completed = false
    let remakeArrived = false
    let highest = -1
    steps.forEach((step, index) => {
      if (step === 'complete') {
        data = recordCompletion(data, anaStarted)
        completed = true
      }
      if (step === 'remake') data = announceOrder(data, remade)
      if (step === 'send1') since[1] = data.ledger.clock
      if (step === 'send2') since[2] = data.ledger.clock
      // GET 1 read the projection before the completion, GET 2 after the remake.
      if (step === 'store1') data = store(data, [anaStarted], since[1], 1)
      if (step === 'store2') data = store(data, [remade], since[2], 2)
      if (step === 'remake' || step === 'store2') remakeArrived = true

      const shown = openOrders(data).find(({ id }) => id === ana.id)
      const story = steps.slice(0, index + 1).join(' → ')
      if (completed && !remakeArrived) expect(shown, `${story}: a completed order is shown`).toBeUndefined()
      if (remakeArrived) expect(shown, `${story}: the remake is not shown`).toEqual(remade)
      if (shown) {
        expect(shown.version, `${story}: the shown version dropped`).toBeGreaterThanOrEqual(highest)
        highest = shown.version
      }
    })
  }
})

test('holds its invariants in every order of announce, hub start, hub completion and two GETs', () => {
  const events = ['announce', 'hubStart', 'hubComplete', 'send1', 'store1', 'send2', 'store2']
  const orderings = permutations(events).filter((steps) =>
    steps.indexOf('send1') < steps.indexOf('store1')
    && steps.indexOf('send2') < steps.indexOf('store2')
    && steps.indexOf('send1') < steps.indexOf('send2'))
  expect(orderings).toHaveLength(630)
  // Another tab started Ana (v1) and completed her (revision 2). GET 1 read the projection before the start, GET 2 after
  // the completion.
  const startedElsewhere = { ...ana, version: 1, preparationStartedAt: '2026-12-02T00:05:00Z' }

  for (const steps of orderings) {
    let data = noOrders
    const since = { 1: 0, 2: 0 }
    let completed = false
    let started = false
    let highest = -1
    steps.forEach((step, index) => {
      if (step === 'announce') data = announceOrder(data, ana)
      if (step === 'hubStart') {
        data = announceOrder(data, startedElsewhere)
        started = true
      }
      if (step === 'hubComplete') {
        data = recordAnnouncedCompletion(data, { id: ana.id, version: 2 })
        completed = true
      }
      if (step === 'send1') since[1] = data.ledger.clock
      if (step === 'send2') since[2] = data.ledger.clock
      if (step === 'store1') data = store(data, [ana], since[1], 1)
      if (step === 'store2') data = store(data, [], since[2], 2)

      const shown = openOrders(data).find(({ id }) => id === ana.id)
      const story = steps.slice(0, index + 1).join(' → ')
      if (completed) expect(shown, `${story}: a completed order is shown`).toBeUndefined()
      if (started && shown) expect(shown, `${story}: the start is not shown`).toEqual(startedElsewhere)
      if (shown) {
        expect(shown.version, `${story}: the shown version dropped`).toBeGreaterThanOrEqual(highest)
        highest = shown.version
      }
    })
  }
})

test('a remake copy and two GETs, the first behind the projection: the GETs sent after the copy arrived decide (6.4 risks a, b)', () => {
  const remade = { ...anaStarted, version: 3, remake: 1, preparationStartedAt: null }
  const events = ['remake', 'send1', 'store1', 'send2', 'store2']
  const orderings = permutations(events).filter((steps) =>
    steps.indexOf('send1') < steps.indexOf('store1')
    && steps.indexOf('send2') < steps.indexOf('store2')
    && steps.indexOf('send1') < steps.indexOf('send2'))
  expect(orderings).toHaveLength(15)
  const cases = [
    // (b) GET 1 read the completed copy (it lacks Ana); GET 2 read the caught-up projection.
    { name: 'b', second: [remade] },
    // (a) the cancel this tab missed: both GETs lack Ana.
    { name: 'a', second: [] },
  ]

  for (const { name, second } of cases) {
    for (const steps of orderings) {
      // Before the steps, this tab completed the started copy (revision 2), after a GET (ordinal 1) listed it.
      let data = recordCompletion(store(undefined, [anaStarted], 0, 1), anaStarted)
      const since = { 1: 0, 2: 0 }
      let remakeAt = Infinity
      steps.forEach((step, index) => {
        if (step === 'remake') {
          data = announceOrder(data, remade)
          remakeAt = data.ledger.clock
        }
        if (step === 'send1') since[1] = data.ledger.clock
        if (step === 'send2') since[2] = data.ledger.clock
        if (step === 'store1') data = store(data, [], since[1], 2)
        if (step === 'store2') data = store(data, second, since[2], 3)

        const shown = openOrders(data).find(({ id }) => id === ana.id)
        const story = `${name}: ${steps.slice(0, index + 1).join(' → ')}`
        if (shown) expect(shown, `${story}: an older copy came back`).toEqual(remade)
        if (steps.slice(0, index + 1).includes('store2')) {
          if (name === 'b') expect(shown, `${story}: the current GET did not show the remake`).toEqual(remade)
          // Hidden when the remake has not arrived yet, or arrived before GET 2 was sent.
          if (name === 'a') {
            expect(shown === undefined, `${story}: wrong after the current GET`).toBe(remakeAt === Infinity || remakeAt <= since[2])
          }
        }
      })
    }
  }
})

test('shows exactly the fetched list, less what this page completed, once a fetch is sent after every change', () => {
  let data = store(undefined, [ana, cleoOrder, deeOrder], 0, 1)
  data = announceOrder(data, benOrder)
  data = recordStart(data, anaStarted)
  data = recordCompletion(data, cleoOrder)
  data = recordConflict(data, deeOrder)
  const anaNewer = { ...anaStarted, version: 2 }
  const cleoFetched = { ...cleoOrder, version: 1 }
  const deeFetched = { ...deeOrder, version: 3 }

  data = store(data, [anaNewer, cleoFetched, deeFetched], data.ledger.clock, 2)

  expect(openOrders(data)).toEqual([anaNewer, deeFetched])
})

test('keeps the later-sent list when an older GET is stored last', () => {
  const stored = store(store(undefined, [cleoOrder], 0, 3), [benOrder], 0, 2)

  expect(stored.fetched?.sent).toBe(3)
  expect(stored.listed).toEqual({ [cleoOrder.id]: cleoOrder, [benOrder.id]: benOrder })
  expect(openOrders(stored)).toEqual([cleoOrder])

  const conflicted = recordConflict(store(undefined, [deeOrder], 0, 1), deeOrder)
  const clock = conflicted.ledger.clock
  const afterBoth = store(store(conflicted, [deeOrder], clock, 3), [deeOrder], clock - 1, 2)
  expect(openOrders(afterBoth)).toEqual([deeOrder])
})

test('never shows an older copy than a stored GET showed, while the later-sent GET decides the list', () => {
  // The earlier-sent GET read Ana after another screen started her; the later-sent one read a projection behind it.
  const earlierStoredFirst = store(store(undefined, [anaStarted], 0, 1), [ana], 0, 2)
  const laterStoredFirst = store(store(undefined, [ana], 0, 2), [anaStarted], 0, 1)

  expect(openOrders(earlierStoredFirst)).toEqual([anaStarted])
  expect(openOrders(laterStoredFirst)).toEqual([anaStarted])
  expect(openOrders(store(earlierStoredFirst, [], 0, 3))).toEqual([])
})

test('a failed completion keeps an announced ticket that a reload sent meanwhile omits', () => {
  const announced = announceOrder(noOrders, benOrder)
  const since = announced.ledger.clock
  const failed = recordFailedCompletion(announced, benOrder)

  expect(openOrders(store(failed, [], since, 1))).toEqual([benOrder])
  expect(openOrders(store(announced, [], since, 1))).toEqual([])
  expect(openOrders(store(failed, [], failed.ledger.clock, 1))).toEqual([])
})

test('a failed completion does not bring back a later remake that a reload sent after it omits (C64-1)', () => {
  // This page sent Complete for v1; the v3 remake arrived, was completed elsewhere, and a GET sent after it omits Ana.
  const listed = store(undefined, [anaStarted], 0, 1)
  const remade = announceOrder(listed, { ...ana, version: 3, remake: 1 })
  const reloaded = store(remade, [], remade.ledger.clock, 2)

  expect(openOrders(recordFailedCompletion(reloaded, anaStarted))).toEqual([])
})

test('reports the newest unresolved conflict until a GET sent after it is stored', () => {
  expect(latestUnresolvedConflict(noOrders)).toBeUndefined()
  expect(latestUnresolvedConflict(undefined)).toBeUndefined()
  const conflicted = recordConflict(store(undefined, [ana, benOrder], 0, 1), ana)
  const clock = conflicted.ledger.clock

  expect(latestUnresolvedConflict(conflicted)).toBe(clock)
  expect(latestUnresolvedConflict(store(conflicted, [], clock - 1, 2))).toBe(clock)
  expect(latestUnresolvedConflict(store(conflicted, [], clock, 2))).toBeUndefined()

  const both = recordConflict(conflicted, benOrder)
  expect(latestUnresolvedConflict(both)).toBe(both.ledger.clock)
  expect(latestUnresolvedConflict(store(both, [], clock, 2))).toBe(both.ledger.clock)
})

test('gives each GET an ordinal above every GET sent before it, stored or not', () => {
  expect(nextGet(undefined)).toEqual({ sent: 1, since: 0 })
  let data = announceOrder(noOrders, ana)
  data = recordSentGet(data, nextGet(data))
  data = recordSentGet(data, nextGet(data))

  expect(nextGet(data)).toEqual({ sent: 4, since: data.ledger.clock })
  // The first GET is stored after the others were sent.
  expect(nextGet(keepNewest(data, fetchResult([], { sent: 1, since: 0 }))).sent).toBe(4)
})

test('a GET sent once a hub message filled the cache outranks the first GET, which went unrecorded', () => {
  // The first GET was sent with nothing cached, so it is not in the log; a hub message then filled the cache.
  const first = nextGet(undefined)
  const announced = announceOrder(noOrders, benOrder)
  const reconnect = nextGet(announced)
  expect(reconnect).toEqual({ sent: 2, since: announced.ledger.clock })

  // The first GET is stored after the reconnect GET was sent: a failure of the reconnect GET still shows.
  const firstStored = keepNewest(recordSentGet(announced, reconnect), fetchResult([ana], first))
  expect(failedLoad(recordFailedGet(firstStored, reconnect, 'down'))).toBe('down')
  // And a list the reconnect GET stored is not replaced by the first GET stored after it.
  const reconnectStored = keepNewest(announced, fetchResult([cleoOrder], reconnect))
  expect(openOrders(keepNewest(reconnectStored, fetchResult([ana], first)))).toEqual([cleoOrder])
})

test('keeps the GET log through writes stored in any order', () => {
  const events = ['send1', 'fail1', 'send2', 'store2', 'announce']
  const orderings = permutations(events).filter((steps) =>
    steps.indexOf('send1') < steps.indexOf('fail1')
    && steps.indexOf('send2') < steps.indexOf('store2')
    && steps.indexOf('send1') < steps.indexOf('send2'))
  expect(orderings).toHaveLength(15)

  for (const steps of orderings) {
    let data = noOrders
    const gets = { 1: nextGet(data), 2: nextGet(data) }
    let highest = { sent: 0, since: 0, failed: 0 }
    // Every write reaches the cache through the query's structuralSharing, as on the page.
    const write = (next: OrdersData) => { data = keepNewest(data, next) }
    steps.forEach((step, index) => {
      if (step === 'send1') {
        gets[1] = nextGet(data)
        write(recordSentGet(data, gets[1]))
      }
      if (step === 'fail1') write(recordFailedGet(data, gets[1], 'down'))
      if (step === 'send2') {
        gets[2] = nextGet(data)
        write(recordSentGet(data, gets[2]))
      }
      if (step === 'store2') write(fetchResult([ana], gets[2]))
      if (step === 'announce') write(announceOrder(data, benOrder))

      const story = steps.slice(0, index + 1).join(' → ')
      const now = { sent: data.gets.sent, since: data.gets.since, failed: data.gets.failed?.sent ?? 0 }
      expect(now.sent, `${story}: the newest send dropped`).toBeGreaterThanOrEqual(highest.sent)
      expect(now.since, `${story}: the clock sent dropped`).toBeGreaterThanOrEqual(highest.since)
      expect(now.failed, `${story}: the newest failure dropped`).toBeGreaterThanOrEqual(highest.failed)
      highest = now
    })
    expect(data.gets, steps.join(' → ')).toEqual({ ...gets[2], failed: { sent: gets[1].sent, message: 'down' } })
  }
})

test('reports a failed load until a list sent after it is stored', () => {
  const data = store(undefined, [ana], 0, 1)
  const failed = recordFailedGet(data, { sent: 2, since: 0 }, 'down')

  expect(failedLoad(data)).toBeUndefined()
  expect(failedLoad(failed)).toBe('down')
  expect(failedLoad(store(failed, [ana], 0, 3))).toBeUndefined()
  expect(failedLoad(undefined)).toBeUndefined()
})

test('a conflict waits for its reload until a GET is sent after it, even one that fails', () => {
  expect(conflictAwaitingReload(undefined)).toBeUndefined()
  const conflicted = recordConflict(store(undefined, [ana, benOrder], 0, 1), ana)
  const clock = conflicted.ledger.clock

  expect(conflictAwaitingReload(conflicted)).toBe(clock)
  expect(conflictAwaitingReload(store(conflicted, [], clock - 1, 2))).toBe(clock)
  const reload = nextGet(conflicted)
  const sent = recordSentGet(conflicted, reload)
  expect(conflictAwaitingReload(sent)).toBeUndefined()
  expect(conflictAwaitingReload(recordFailedGet(sent, reload, 'down'))).toBeUndefined()

  const second = recordConflict(recordFailedGet(sent, reload, 'down'), benOrder)
  expect(conflictAwaitingReload(second)).toBe(second.ledger.clock)
})

function permutations<T>(items: T[]): T[][] {
  if (items.length <= 1) return [items]
  return items.flatMap((item, index) =>
    permutations([...items.slice(0, index), ...items.slice(index + 1)]).map((rest) => [item, ...rest]))
}
