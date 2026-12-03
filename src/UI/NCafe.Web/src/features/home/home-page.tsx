import { ArrowUpRight } from 'lucide-react'
import { Link } from 'react-router'
import { Card, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { stations } from '@/lib/stations'

export function HomePage() {
  return (
    <>
      <section className="cafe-hero relative isolate flex min-h-72 items-end overflow-hidden rounded-2xl p-6 sm:min-h-80 sm:p-10 lg:min-h-88 lg:p-12">
        <div className="max-w-md">
          <h1 className="text-5xl font-semibold tracking-[-0.07em] sm:text-7xl">NCafe</h1>
          <p className="mt-4 max-w-[32ch] text-base/relaxed text-[#f1dac8] sm:text-lg">
            An event-sourced café, from the menu to the moment an order is ready.
          </p>
        </div>
      </section>
      <section aria-labelledby="stations-heading">
        <h2 id="stations-heading" className="mb-4 text-lg font-semibold tracking-tight">Stations</h2>
        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          {Object.values(stations).map(({ path, title, description, icon: Icon }) => (
            <Link key={path} to={path} className="group rounded-xl focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-ring" aria-label={title}>
              <Card className="h-full shadow-sm motion-safe:transition hover:bg-secondary/60 hover:ring-primary/30 motion-safe:group-hover:-translate-y-0.5">
                <CardHeader className="gap-2 [--card-spacing:--spacing(5)]">
                  <div className="mb-3 flex items-start justify-between">
                    <span className="grid size-10 place-items-center rounded-lg bg-accent text-accent-foreground">
                      <Icon aria-hidden className="size-5" />
                    </span>
                    <ArrowUpRight aria-hidden className="size-4 text-muted-foreground group-hover:text-primary" />
                  </div>
                  <CardTitle className="text-lg font-semibold tracking-tight">{title}</CardTitle>
                  <CardDescription>{description}</CardDescription>
                </CardHeader>
              </Card>
            </Link>
          ))}
        </div>
      </section>
    </>
  )
}
