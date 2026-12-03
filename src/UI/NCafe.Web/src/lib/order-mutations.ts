import type { Mutation } from '@tanstack/react-query'

export function pendingOrderId({ state: { variables } }: Mutation<unknown, Error, unknown, unknown>) {
  return variables && typeof variables === 'object' && 'id' in variables ? variables.id : undefined
}
