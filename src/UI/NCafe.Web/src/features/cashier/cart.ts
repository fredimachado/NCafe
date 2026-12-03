export type Product = { id: string; name: string; price: number }
export type CartLine = { productId: string; name: string; unitPrice: number; quantity: number }
export type Cart = { lines: CartLine[] }

export type CartAction =
  | { type: 'add'; product: Product }
  | { type: 'decrement'; productId: string }
  | { type: 'remove'; productId: string }
  | { type: 'restoreLine'; line: CartLine; index: number }
  // The line as the server order stores it: a line keeps the name and price it was first added with.
  | { type: 'confirmLine'; productId: string; name: string; unitPrice: number }
  | { type: 'reset' }

export const emptyCart: Cart = { lines: [] }

export function cartReducer(cart: Cart, action: CartAction): Cart {
  switch (action.type) {
    case 'add': {
      const { id, name, price } = action.product
      const inCart = cart.lines.some((line) => line.productId === id)
      return {
        ...cart,
        lines: inCart
          ? cart.lines.map((line) => line.productId === id ? { ...line, quantity: line.quantity + 1 } : line)
          : [...cart.lines, { productId: id, name, unitPrice: price, quantity: 1 }],
      }
    }
    case 'decrement':
      return {
        ...cart,
        lines: cart.lines.flatMap((line) => {
          if (line.productId !== action.productId) return [line]
          return line.quantity > 1 ? [{ ...line, quantity: line.quantity - 1 }] : []
        }),
      }
    case 'remove':
      return { ...cart, lines: cart.lines.filter((line) => line.productId !== action.productId) }
    case 'restoreLine': {
      // Puts units back: an add made after the change may have re-created the line, and its units stay. The restored
      // line is the one the order still stores, so its name and price win over the re-created line's menu values.
      const { line: restored, index } = action
      const inCart = cart.lines.some((line) => line.productId === restored.productId)
      return {
        ...cart,
        lines: inCart
          ? cart.lines.map((line) => line.productId === restored.productId
            ? { ...line, name: restored.name, unitPrice: restored.unitPrice, quantity: line.quantity + restored.quantity }
            : line)
          : cart.lines.toSpliced(Math.min(index, cart.lines.length), 0, restored),
      }
    }
    case 'confirmLine': {
      // The line may have been undone or removed meanwhile; then there is nothing to confirm.
      const { productId, name, unitPrice } = action
      if (!cart.lines.some((line) => line.productId === productId)) return cart
      return { ...cart, lines: cart.lines.map((line) => line.productId === productId ? { ...line, name, unitPrice } : line) }
    }
    case 'reset':
      return emptyCart
  }
}

export function cartTotal(cart: Cart): number {
  return cart.lines.reduce((total, line) => total + line.quantity * line.unitPrice, 0)
}

/** "1 item", "3 items": the number of units in the cart, not the number of lines. */
export function cartItemsLabel(cart: Cart): string {
  const count = cart.lines.reduce((sum, line) => sum + line.quantity, 0)
  return `${count} ${count === 1 ? 'item' : 'items'}`
}
