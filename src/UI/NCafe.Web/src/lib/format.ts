const currency = new Intl.NumberFormat(undefined, { style: 'currency', currency: 'USD' })
const relativeTime = new Intl.RelativeTimeFormat(undefined, { numeric: 'always' })

export function formatCurrency(amount: number): string {
  return currency.format(amount)
}

/** The mark on a remade order: the first remake is just "Remake", later ones carry their number. */
export function remakeLabel(remake: number): string {
  return remake === 1 ? 'Remake' : `Remake ${remake}`
}

export function formatRelativeTime(iso: string, now: Date): string {
  const seconds = (Date.parse(iso) - now.getTime()) / 1000
  if (Math.abs(seconds) < 60) return 'just now'
  if (Math.abs(seconds) < 3600) return relativeTime.format(Math.trunc(seconds / 60), 'minute')
  return relativeTime.format(Math.trunc(seconds / 3600), 'hour')
}
