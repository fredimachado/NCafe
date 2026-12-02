import { useReducer, useRef, useState } from 'react'
import { toast } from 'sonner'
import { z } from 'zod'
import { apiFetch, isVersionConflict } from '@/lib/api'
import { cartReducer, emptyCart, type CartAction, type CartLine, type Product } from './cart'
import { createSerialQueue } from './serial-queue'

type ServerOrder = { id: string; version: number }
const version = z.number().int().nonnegative()
const createdOrderSchema = z.object({ id: z.string().min(1), version })
const writtenSchema = z.object({ version })

// Rejects a write whose generation ended (placed or abandoned) before it ran: it never reaches the server.
class EndedOrderError extends Error {}

function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : String(error)
}

function toastConflict() {
  toast.error('This order was changed elsewhere', { description: 'Start the order again.' })
}

/**
 * Owns the cart and is the only writer of the server order. Every server call goes through one serial
 * queue, so the order is created once and items reach the server in the order they were clicked.
 * The screen updates first; a failed call rolls the affected line back to what it was before the click.
 *
 * A generation is the lifetime of one server order in the cart. It ends when the order is placed, when a version
 * conflict abandons it, or when creating it fails. Writes and dialogs belong to the generation they started in, a
 * write whose generation has ended never reaches the server, and only a product add may create the order.
 */
export function useCart(cashierBaseAddress: string) {
  const [cart, dispatch] = useReducer(cartReducer, emptyCart)
  // The render copy, for dialogs; queued tasks read the ref, not a render closure that predates a change.
  const [generation, setGeneration] = useState(0)
  const generationRef = useRef(0)
  const orderRef = useRef<ServerOrder | null>(null)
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

  // request returns the order after its write, or null when the write ends the order (place).
  function withOrder(
    startedIn: number,
    mayCreate: boolean,
    request: (order: ServerOrder) => Promise<ServerOrder | null>,
  ) {
    return enqueue.current(async () => {
      if (startedIn !== generationRef.current) throw new EndedOrderError()
      const order = orderRef.current ?? (mayCreate ? await createOrder() : null)
      if (!order) throw new EndedOrderError()
      try {
        const next = await request(order)
        if (next) orderRef.current = next
        else endOrder()
      } catch (error) {
        if (isVersionConflict(error)) endOrder()
        throw error
      }
    })
  }

  const write = (path: string, order: ServerOrder, body: object) =>
    post(path, { orderId: order.id, version: order.version, ...body })
      .then((response) => ({ ...order, version: writtenSchema.parse(response).version }))

  function changeLine(
    productId: string,
    optimistic: CartAction,
    failure: string,
    startedIn: number,
    mayCreate: boolean,
    request: (order: ServerOrder) => Promise<ServerOrder>,
  ) {
    if (startedIn !== generationRef.current) return
    const index = cart.lines.findIndex((line) => line.productId === productId)
    const line = cart.lines[index] as CartLine | undefined
    const rollback: CartAction = line ? { type: 'restoreLine', line, index } : { type: 'remove', productId }

    dispatch(optimistic)
    withOrder(startedIn, mayCreate, request).catch((error: unknown) => {
      if (error instanceof EndedOrderError) return
      if (isVersionConflict(error)) {
        // The cart is already empty, so there is nothing to roll back.
        toastConflict()
        return
      }
      toast.error(failure, { description: errorMessage(error) })
      // A failed create has already ended the generation and emptied the cart; there is no line to roll back.
      if (startedIn === generationRef.current) dispatch(rollback)
    })
  }

  return {
    cart,
    generation,
    add: (product: Product) => changeLine(
      product.id, { type: 'add', product }, `Couldn’t add ${product.name}`, generationRef.current, true,
      (order) => write('orders/add-item', order, { productId: product.id, quantity: 1 }),
    ),
    decrement: ({ productId, name }: CartLine) => changeLine(
      productId, { type: 'decrement', productId }, `Couldn’t update ${name}`, generationRef.current, false,
      (order) => write('orders/remove-item', order, { productId, quantity: 1 }),
    ),
    remove: ({ productId, name, quantity }: CartLine, openedIn: number) => changeLine(
      productId, { type: 'remove', productId }, `Couldn’t remove ${name}`, openedIn, false,
      (order) => write('orders/remove-item', order, { productId, quantity }),
    ),
    /** Resolves true when the cart is done with this order: placed, ended by a version conflict, or already ended. */
    place: (customerName: string, openedIn: number) => withOrder(openedIn, false, async (order) => {
      await post('orders/place', { orderId: order.id, customer: { name: customerName }, version: order.version })
      return null
    }).then(
      () => {
        toast.success(`Order placed for ${customerName}`)
        return true
      },
      (error: unknown) => {
        // The cart was already reset and the dialog closed.
        if (error instanceof EndedOrderError) return true
        if (isVersionConflict(error)) {
          toastConflict()
          return true
        }
        toast.error('Couldn’t place the order', { description: errorMessage(error) })
        return false
      },
    ),
  }
}
