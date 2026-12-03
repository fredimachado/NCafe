import { expect, test } from 'vitest'
import { cartReducer, cartTotal, emptyCart, type Cart, type CartLine } from './cart'

const latte = { id: 'latte', name: 'Latte', price: 4.9 }
const mocha = { id: 'mocha', name: 'Mocha', price: 5.4 }

const line = (product: typeof latte, quantity: number): CartLine =>
  ({ productId: product.id, name: product.name, unitPrice: product.price, quantity })

test('adding the same product twice gives one line with quantity 2', () => {
  const cart = [latte, latte].reduce<Cart>((c, product) => cartReducer(c, { type: 'add', product }), emptyCart)

  expect(cart.lines).toEqual([line(latte, 2)])
})

test('decrementing a line at quantity 1 removes it', () => {
  const cart: Cart = { lines: [line(latte, 1), line(mocha, 2)] }

  expect(cartReducer(cart, { type: 'decrement', productId: 'latte' }).lines).toEqual([line(mocha, 2)])
})

test('the total sums quantity times unit price', () => {
  const cart: Cart = { lines: [line(latte, 2), line(mocha, 1)] }

  expect(cartTotal(cart)).toBeCloseTo(2 * 4.9 + 5.4)
})

test('restoreLine puts a removed quantity-3 line back at its index', () => {
  const before: Cart = { lines: [line(mocha, 1), line(latte, 3), line({ id: 'tea', name: 'Tea', price: 3 }, 1)] }
  const removed = cartReducer(before, { type: 'remove', productId: 'latte' })

  expect(cartReducer(removed, { type: 'restoreLine', line: line(latte, 3), index: 1 })).toEqual(before)
})

test('restoreLine adds the units back to a line a later add re-created', () => {
  const before: Cart = { lines: [line(latte, 3)] }
  const removed = cartReducer(before, { type: 'remove', productId: 'latte' })
  const readded = cartReducer(removed, { type: 'add', product: latte })

  expect(cartReducer(readded, { type: 'restoreLine', line: line(latte, 3), index: 0 }).lines).toEqual([line(latte, 4)])
})

test("restoreLine onto a line a later add re-created brings back the stored line's name and price", () => {
  // The order stores the line as "Latte" at 4.60; the menu now says "Flat white" at 4.80.
  const stored = { productId: 'latte', name: 'Latte', unitPrice: 4.6, quantity: 1 }
  const removed = cartReducer({ lines: [stored] }, { type: 'remove', productId: 'latte' })
  const readded = cartReducer(removed, { type: 'add', product: { id: 'latte', name: 'Flat white', price: 4.8 } })

  const restored = cartReducer(readded, { type: 'restoreLine', line: stored, index: 0 })

  expect(restored.lines).toEqual([{ ...stored, quantity: 2 }])
  // The re-add is refused too: its unit goes, the stored line stays as the order has it.
  expect(cartReducer(restored, { type: 'decrement', productId: 'latte' }).lines).toEqual([stored])
})

test("confirmLine sets the line's name and unit price and keeps its quantity", () => {
  const cart: Cart = { lines: [line(mocha, 1), line(latte, 2)] }

  const confirmed = cartReducer(cart, { type: 'confirmLine', productId: 'latte', name: 'Latte', unitPrice: 5.2 })

  expect(confirmed.lines).toEqual([line(mocha, 1), { productId: 'latte', name: 'Latte', unitPrice: 5.2, quantity: 2 }])
})

test('confirmLine on a missing line changes nothing', () => {
  const cart: Cart = { lines: [line(mocha, 1)] }

  expect(cartReducer(cart, { type: 'confirmLine', productId: 'latte', name: 'Latte', unitPrice: 5.2 })).toBe(cart)
})
