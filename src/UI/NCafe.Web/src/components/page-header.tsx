import type { ReactNode } from 'react'

export function PageHeader({ title, description, actions }: {
  title: string
  description?: string
  actions?: ReactNode
}) {
  return (
    <header className="flex flex-wrap items-end justify-between gap-4">
      <div className="space-y-2">
        <h1 className="text-3xl font-semibold tracking-tight sm:text-4xl">{title}</h1>
        {description && <p className="text-sm/relaxed text-muted-foreground sm:text-base">{description}</p>}
      </div>
      {actions}
    </header>
  )
}
