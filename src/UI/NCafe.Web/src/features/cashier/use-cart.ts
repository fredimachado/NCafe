import { useReducer, useRef, useState } from 'react'
import { toast } from 'sonner'
import { z } from 'zod'
import { apiFetch, isVersionConflict } from '@/lib/api'
import { cartReducer, emptyCart, type CartAction, type CartLine, type Product } from './cart'
import type { PayableOrder } from './payment'
import { createSerialQueue } from './serial-queue'

type ServerOrder = { id: string; version: number }
const version = z.number().int().nonnegative()
const createdOrderSchema = z.object({ id: z.string().min(1), version })
const writtenSchema = z.object({ version })
const placedSchema = z.object({ version, total: z.number().positive() })
// The line as the order stores it after an add, which may differ from a stale menu.
const addedSchema = z.object({ version, name: z.string().min(1), unitPrice: z.number().positive() })

// Rejects a write whose generation ended (placed or abandoned) before it ran: it never reaches the server.
class EndedOrderError extends Error {}

export type PlaceOutcome =
  | { kind: 'placed'; order: PayableOrder }
  | { kind: 'ended' }
  | { kind: 'kept' }

function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : String(error)
}

function toastConflict() {
  toast.error('This order was changed elsewhere', { description: 'Start the order again.' })
}

/**
 * Owns the cart and is the only writer before placement. Every cart write goes through one serial
 * queue, so the order is created once and items reach the server in the order they were clicked.
 * The screen updates first; a failed call undoes only its own change, so changes that settle in any order
 * leave the line right. A line's decrement and remove wait for its pending adds (isAdding), because they
 * send the displayed quantity and an add that is later refused must not be part of it.
 *
 * A generation is the lifetime of one server order in the cart. It ends on place or cancel, when a version
 * conflict abandons it, or when creating it fails. Writes and dialogs belong to the generation they started in, a
 * write whose generation has ended never reaches the server, and only a product add may create the order.
 */
export function useCart(cashierBaseAddress: string) {
  const [cart, dispatch] = useReducer(cartReducer, emptyCart)
  // The render copy, for dialogs; queued tasks read the ref, not a render closure that predates a change.
  const [generation, setGeneration] = useState(0)
  const generationRef = useRef(0)
  const orderRef = useRef<ServerOrder | null>(null)
  // Keyed by generation and product, so an add that settles after its generation ended never touches a newer line.
  const [pendingAdds, setPendingAdds] = useState<Record<string, number>>({})
  const enqueue = useRef(createSerialQueue())

  const post = (path: string, body: unknown) => apiFetch<unknown>(cashierBaseAddress, path, { body })

  function endOrder() {
    generationRef.current += 1
    setGeneration(generationRef.current)
    orderRef.current = null
    dispatch({ type: 'reset' })
  }

  async function createOrder(): Promise<ServerOrder> {
    try {
      const order = createdOrderSchema.parse(await post('orders', { createdBy: 'cashier-1' }))
      orderRef.current = order
      return order
    } catch (error) {
      // The generation ends, not only the lines, so writes queued behind the create and open dialogs go with it.
      endOrder()
      throw error
    }
  }

  function withOrder<T>(
    startedIn: number,
    mayCreate: boolean,
    request: (order: ServerOrder) => Promise<T>,
  ) {
    return enqueue.current(async () => {
      if (startedIn !== generationRef.current) throw new EndedOrderError()
      const order = orderRef.current ?? (mayCreate ? await createOrder() : null)
      if (!order) throw new EndedOrderError()
      try {
        return await request(order)
      } catch (error) {
        if (isVersionConflict(error)) endOrder()
        throw error
      }
    })
  }

  const write = (path: string, order: ServerOrder, body: object) =>
    post(path, { orderId: order.id, version: order.version, ...body })
      .then((response) => ({ ...order, version: writtenSchema.parse(response).version }))

  // `undo` reverses only `optimistic`, whatever other changes to the line settled in between.
  function changeLine(
    optimistic: CartAction,
    undo: CartAction,
    failure: string,
    startedIn: number,
    mayCreate: boolean,
    request: (order: ServerOrder) => Promise<ServerOrder>,
  ) {
    if (startedIn !== generationRef.current) return Promise.resolve()
    dispatch(optimistic)
    return withOrder(startedIn, mayCreate, async (order) => {
      orderRef.current = await request(order)
    }).catch((error: unknown) => {
      if (error instanceof EndedOrderError) return
      if (isVersionConflict(error)) {
        // The cart is already empty, so there is nothing to roll back.
        toastConflict()
        return
      }
      toast.error(failure, { description: errorMessage(error) })
      // A failed create has already ended the generation and emptied the cart; there is no line to undo.
      if (startedIn === generationRef.current) dispatch(undo)
    })
  }

  const indexOf = (productId: string) => cart.lines.findIndex((line) => line.productId === productId)
  const pendingKey = (startedIn: number, productId: string) => `${startedIn}:${productId}`

  function countPendingAdd(key: string, change: 1 | -1) {
    setPendingAdds(({ [key]: count = 0, ...others }) => count + change === 0 ? others : { ...others, [key]: count + change })
  }

  return {
    cart,
    generation,
    isAdding: (productId: string) => pendingKey(generation, productId) in pendingAdds,
    /** Whether any add of the current order is pending: until it settles, the cart may not show the price the order stores. */
    hasPendingAdds: Object.keys(pendingAdds).some((key) => key.startsWith(pendingKey(generation, ''))),
    add: (product: Product) => {
      const startedIn = generationRef.current
      const key = pendingKey(startedIn, product.id)
      countPendingAdd(key, 1)
      // Settles on every outcome, a write dropped because its generation ended included.
      void changeLine(
        { type: 'add', product }, { type: 'decrement', productId: product.id }, `Couldn’t add ${product.name}`,
        startedIn, true,
        async (order) => {
          const added = addedSchema.parse(
            await post('orders/add-item', { orderId: order.id, version: order.version, productId: product.id, quantity: 1 }))
          if (startedIn === generationRef.current) {
            dispatch({ type: 'confirmLine', productId: product.id, name: added.name, unitPrice: added.unitPrice })
          }
          return { ...order, version: added.version }
        },
      ).finally(() => countPendingAdd(key, -1))
    },
    decrement: (line: CartLine) => void changeLine(
      { type: 'decrement', productId: line.productId },
      { type: 'restoreLine', line: { ...line, quantity: 1 }, index: indexOf(line.productId) },
      `Couldn’t update ${line.name}`, generationRef.current, false,
      (order) => write('orders/remove-item', order, { productId: line.productId, quantity: 1 }),
    ),
    remove: (line: CartLine, openedIn: number) => void changeLine(
      { type: 'remove', productId: line.productId },
      { type: 'restoreLine', line, index: indexOf(line.productId) },
      `Couldn’t remove ${line.name}`, openedIn, false,
      (order) => write('orders/remove-item', order, { productId: line.productId, quantity: line.quantity }),
    ),
    cancel: (openedIn: number): Promise<void> =>
      withOrder(openedIn, false, async (order) => {
        await post('orders/cancel', { orderId: order.id, version: order.version })
        endOrder()
        toast.success('Order canceled')
      }).catch((error: unknown) => {
        if (error instanceof EndedOrderError) return
        if (isVersionConflict(error)) {
          toastConflict()
          return
        }
        toast.error('Couldn’t cancel the order', { description: errorMessage(error) })
      }),
    place: (customerName: string, openedIn: number): Promise<PlaceOutcome> =>
      withOrder<PlaceOutcome>(openedIn, false, async (order) => {
        const response = await post('orders/place', { orderId: order.id, customer: { name: customerName }, version: order.version })
        const placed = placedSchema.safeParse(response)
        // A successful POST ends the cart even if its answer cannot open the payment dialog.
        endOrder()
        toast.success(`Order placed for ${customerName}`)
        if (!placed.success) return { kind: 'ended' }
        return { kind: 'placed', order: { id: order.id, customerName, ...placed.data, paymentDeclineReason: null } }
      }).catch((error: unknown) => {
        // The cart was already reset and the dialog closed.
        if (error instanceof EndedOrderError) return { kind: 'ended' }
        if (isVersionConflict(error)) {
          toastConflict()
          return { kind: 'ended' }
        }
        toast.error('Couldn’t place the order', { description: errorMessage(error) })
        return { kind: 'kept' }
      }),
  }
}
