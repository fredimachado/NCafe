import { z } from 'zod'
import type { PlacedOrder } from './orders'

// Contract with FakePaymentGateway.DecliningToken in NCafe.Cashier.Api. Any other token is approved.
export const decliningTestCard = 'tok_decline'
export const approvingTestCard = 'tok_approve'
export const refundFailingTestCard = 'tok_refund_fail'
// Contract with FakePaymentGateway.UnreachableToken: the first charge fails as if the gateway could not be reached.
export const unreachableTestCard = 'tok_unreachable'
export const payKey = ['cashier', 'pay']

export const paymentOutcomeSchema = z.object({
  version: z.number().int().nonnegative(),
  payment: z.enum(['Paid', 'Declined']),
  declineReason: z.string().nullable(),
})

export type PayableOrder = Pick<PlacedOrder, 'id' | 'version' | 'customerName' | 'total' | 'paymentDeclineReason'>
