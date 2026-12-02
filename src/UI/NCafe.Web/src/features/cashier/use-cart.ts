import { useReducer, useRef } from 'react'
import { toast } from 'sonner'
import { z } from 'zod'
import { apiFetch } from '@/lib/api'
import { cartReducer, emptyCart, type CartAction, type CartLine, type Product } from './cart'
import { createSerialQueue } from './serial-queue'

const orderIdSchema = z.string().min(1)

function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : String(error)
}

/**
 * Owns the cart and is the only writer of the server order. Every server call goes through one serial
 * queue, so the order is created once and items reach the server in the order they were clicked.
 * The screen updates first; a failed call rolls the affected line back to what it was before the click.
 */
export function useCart(cashierBaseAddress: string) {
  const [cart, dispatch] = useReducer(cartReducer, emptyCart)
  const enqueue = useRef(createSerialQueue())
  // Queued tasks read the order id here, not from a render closure that predates the order.
  const orderIdRef = useRef<string | null>(null)

  const post = (path: string, body: unknown) => apiFetch<unknown>(cashierBaseAddress, path, { body })

  async function createOrder() {
    try {
      const orderId = orderIdSchema.parse(await post('orders', { createdBy: 'cashier-1' }))
      orderIdRef.current = orderId
      dispatch({ type: 'orderCreated', orderId })
      return orderId
    } catch (error) {
      dispatch({ type: 'reset' })
      throw error
    }
  }

  const withOrder = (request: (orderId: string) => Promise<unknown>) =>
    enqueue.current(async () => request(orderIdRef.current ?? await createOrder()))

  function changeLine(
    productId: string,
    optimistic: CartAction,
    failure: string,
    request: (orderId: string) => Promise<unknown>,
  ) {
    const index = cart.lines.findIndex((line) => line.productId === productId)
    const line = cart.lines[index] as CartLine | undefined
    const rollback: CartAction = line ? { type: 'restoreLine', line, index } : { type: 'remove', productId }

    dispatch(optimistic)
    withOrder(request).catch((error: unknown) => {
      toast.error(failure, { description: errorMessage(error) })
      // A failed create has already reset the cart; there is no line to roll back.
      if (orderIdRef.current) dispatch(rollback)
    })
  }

  return {
    cart,
    add: (product: Product) => changeLine(
      product.id, { type: 'add', product }, `Couldn’t add ${product.name}`,
      (orderId) => post('orders/add-item', { orderId, productId: product.id, quantity: 1 }),
    ),
    decrement: ({ productId, name }: CartLine) => changeLine(
      productId, { type: 'decrement', productId }, `Couldn’t update ${name}`,
      (orderId) => post('orders/remove-item', { orderId, productId, quantity: 1 }),
    ),
    remove: ({ productId, name, quantity }: CartLine) => changeLine(
      productId, { type: 'remove', productId }, `Couldn’t remove ${name}`,
      (orderId) => post('orders/remove-item', { orderId, productId, quantity }),
    ),
    /** Resolves true when the order was placed and the cart reset. */
    place: (customerName: string) => withOrder(async (orderId) => {
      await post('orders/place', { orderId, customer: { name: customerName } })
      orderIdRef.current = null
      dispatch({ type: 'reset' })
    }).then(
      () => {
        toast.success(`Order placed for ${customerName}`)
        return true
      },
      (error: unknown) => {
        toast.error('Couldn’t place the order', { description: errorMessage(error) })
        return false
      },
    ),
  }
}
