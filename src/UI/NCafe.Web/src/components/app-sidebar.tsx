import { Coffee, House } from 'lucide-react'
import { Link, NavLink } from 'react-router'
import {
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarGroup,
  SidebarGroupContent,
  SidebarGroupLabel,
  SidebarHeader,
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarSeparator,
  useSidebar,
} from '@/components/ui/sidebar'
import { stations } from '@/lib/stations'

const activeClass = 'aria-[current=page]:bg-sidebar-accent aria-[current=page]:font-semibold aria-[current=page]:text-sidebar-accent-foreground'

export function AppSidebar() {
  const { setOpenMobile } = useSidebar()
  const closeMobile = () => setOpenMobile(false)

  return (
    <Sidebar variant="inset" collapsible="icon">
      <SidebarHeader className="gap-3 px-3 pt-3">
        <SidebarMenu>
          <SidebarMenuItem>
            <SidebarMenuButton asChild size="lg" className="gap-2.5" tooltip="NCafe">
              <Link to="/" onClick={closeMobile} aria-label="NCafe home">
                <span className="grid size-8 shrink-0 place-items-center rounded-lg bg-sidebar-primary text-sidebar-primary-foreground">
                  <Coffee className="size-4" />
                </span>
                <span className="text-lg font-semibold tracking-tight">NCafe</span>
              </Link>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarHeader>
      <SidebarContent className="px-2">
        <nav aria-label="Main navigation">
          <SidebarGroup>
            <SidebarMenu>
              <SidebarMenuItem>
                <SidebarMenuButton asChild tooltip="Home" className={activeClass}>
                  <NavLink to="/" end aria-label="Home" onClick={closeMobile}>
                    <House /> <span>Home</span>
                  </NavLink>
                </SidebarMenuButton>
              </SidebarMenuItem>
            </SidebarMenu>
          </SidebarGroup>
          <SidebarGroup>
            <SidebarGroupLabel>Stations</SidebarGroupLabel>
            <SidebarGroupContent>
              <SidebarMenu>
                {Object.values(stations).map(({ path, title, icon: Icon }) => (
                  <SidebarMenuItem key={path}>
                    <SidebarMenuButton asChild tooltip={title} className={activeClass}>
                      <NavLink to={path} aria-label={title} onClick={closeMobile}>
                        {({ isActive }) => (
                          <>
                            <Icon />
                            <span>{title}</span>
                            {isActive && <span aria-hidden className="ml-auto size-1.5 rounded-full bg-primary group-data-[collapsible=icon]:hidden" />}
                          </>
                        )}
                      </NavLink>
                    </SidebarMenuButton>
                  </SidebarMenuItem>
                ))}
              </SidebarMenu>
            </SidebarGroupContent>
          </SidebarGroup>
        </nav>
      </SidebarContent>
      <SidebarFooter className="px-4 pb-4 group-data-[collapsible=icon]:hidden">
        <SidebarSeparator className="mx-0 w-full" />
        <p className="px-1 py-2 text-xs text-muted-foreground">Event-sourced demo</p>
      </SidebarFooter>
    </Sidebar>
  )
}
