import { useId } from 'react'
import { Check, LoaderCircle, Play } from 'lucide-react'
import { Avatar, AvatarFallback } from '@/components/ui/avatar'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardFooter, CardHeader } from '@/components/ui/card'
import { formatRelativeTime, remakeLabel } from '@/lib/format'
import { cn } from '@/lib/utils'
import type { BaristaOrder } from './orders'

export function OrderTicket({ order, now, pending, onStart, onComplete }: {
  order: BaristaOrder
  now: Date
  // A start for this ticket is in flight; a ticket being completed is not rendered.
  pending: boolean
  onStart(): void
  onComplete(): void
}) {
  const heading = useId()
  const initials = order.customerName.trim().split(/\s+/).slice(0, 2).map((name) => name[0]).join('').toUpperCase()
  const age = (now.getTime() - Date.parse(order.orderPlacedAt)) / 60_000
  const ageTint = age > 10 ? 'text-red-700 dark:text-red-300'
    : age > 5 ? 'text-amber-700 dark:text-amber-300' : 'text-muted-foreground'
  const started = order.preparationStartedAt !== null

  return (
    <Card role="article" aria-labelledby={heading} className="shadow-sm [--card-spacing:--spacing(5)] motion-safe:animate-in motion-safe:fade-in motion-safe:slide-in-from-bottom-2">
      <CardHeader className="flex items-center gap-3">
        <Avatar size="lg" aria-hidden className="size-10">
          <AvatarFallback className="bg-primary/10 font-semibold text-primary">{initials}</AvatarFallback>
        </Avatar>
        <div className="min-w-0 flex-1">
          <h2 id={heading} className="text-base leading-tight font-semibold wrap-break-word">{order.customerName}</h2>
          <time dateTime={order.orderPlacedAt} className={cn('mt-1 block font-mono text-xs tabular-nums', ageTint)}>
            {formatRelativeTime(order.orderPlacedAt, now)}
          </time>
        </div>
        {order.remake > 0 && <Badge variant="outline" className="shrink-0">{remakeLabel(order.remake)}</Badge>}
        {started && <Badge variant="secondary" className="shrink-0">Preparing</Badge>}
      </CardHeader>
      <CardContent className="flex-1">
        <ul className="divide-y divide-border border-t">
          {order.items.map((item, index) => (
            <li key={index} className="flex items-baseline gap-2 py-2">
              <span className="shrink-0 font-mono text-xs text-muted-foreground tabular-nums">{item.quantity} ×</span>
              <span className="wrap-anywhere">{item.name}</span>
            </li>
          ))}
        </ul>
      </CardContent>
      <CardFooter className="gap-2">
        {!started && (
          <Button type="button" variant="outline" className="h-10 flex-1" disabled={pending} aria-busy={pending} onClick={onStart}>
            {pending ? <LoaderCircle aria-hidden className="motion-safe:animate-spin" /> : <Play aria-hidden />}
            Start
          </Button>
        )}
        <Button type="button" className="h-10 flex-1" disabled={pending} aria-busy={pending} onClick={onComplete}>
          {/* A reload can show the ticket as started while this page's Start is still in flight. */}
          {pending && started ? <LoaderCircle aria-hidden className="motion-safe:animate-spin" /> : <Check aria-hidden />}
          Complete
        </Button>
        {pending && <span role="status" className="sr-only">Starting…</span>}
      </CardFooter>
    </Card>
  )
}
