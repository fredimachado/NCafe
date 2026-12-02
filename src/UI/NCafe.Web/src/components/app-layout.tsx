import { useEffect } from 'react'
import { ChevronRight } from 'lucide-react'
import { Link, Outlet, useMatches } from 'react-router'
import { AppSidebar } from '@/components/app-sidebar'
import { ModeToggle } from '@/components/mode-toggle'
import { Separator } from '@/components/ui/separator'
import { SidebarInset, SidebarProvider, SidebarTrigger } from '@/components/ui/sidebar'
import { TooltipProvider } from '@/components/ui/tooltip'

export function AppLayout() {
  const match = useMatches().at(-1)
  const page = typeof match?.handle === 'string' ? match.handle : 'Home'

  useEffect(() => {
    document.title = `${page} · NCafe`
  }, [page])

  return (
    <TooltipProvider>
      <SidebarProvider>
        <AppSidebar />
        <SidebarInset className="min-w-0 md:ring-1 md:ring-border">
          <header className="flex h-14 shrink-0 items-center gap-3 border-b px-4 sm:px-6">
            <SidebarTrigger className="-ml-1" />
            <Separator orientation="vertical" className="data-vertical:self-center data-vertical:h-4" />
            <nav aria-label="Breadcrumb" className="flex min-w-0 items-center gap-2 text-sm">
              <Link to="/" className="text-muted-foreground hover:text-foreground">NCafe</Link>
              <ChevronRight aria-hidden className="size-3.5 shrink-0 text-muted-foreground" />
              <span aria-current="page" className="truncate font-medium">{page}</span>
            </nav>
            <div className="ml-auto"><ModeToggle /></div>
          </header>
          <div className="mx-auto flex w-full max-w-7xl flex-col gap-7 px-4 py-6 sm:p-8 lg:px-10 lg:py-9">
            <Outlet />
          </div>
        </SidebarInset>
      </SidebarProvider>
    </TooltipProvider>
  )
}
