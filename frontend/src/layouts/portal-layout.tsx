import { Menu, PanelLeftClose, PanelLeftOpen } from 'lucide-react'
import { Suspense, useState } from 'react'
import { Link, NavLink, Outlet } from 'react-router-dom'
import { homePortal, PORTALS, visibleNav, type Portal, type PortalId } from '@/app/navigation'
import { AppBreadcrumbs } from '@/components/app-breadcrumbs'
import { AppLogo } from '@/components/app-logo'
import { SectionLabel } from '@/components/editorial'
import { NotificationsBell } from '@/components/notifications-bell'
import { SkipLink } from '@/components/skip-link'
import { ErrorState, LoadingState } from '@/components/states'
import { ThemeToggle } from '@/components/theme-toggle'
import { Button } from '@/components/ui/button'
import { ScrollArea } from '@/components/ui/scroll-area'
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle, SheetTrigger } from '@/components/ui/sheet'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { useCurrentUser, usePermissions } from '@/features/auth/session'
import { LiveNotifications } from '@/features/notifications/live-notifications'
import { UserMenu } from '@/features/auth/user-menu'
import { cn } from '@/lib/utils'

const SIDEBAR_KEY = 'eventflow.sidebar'

function readCollapsed(): boolean {
  try {
    return localStorage.getItem(SIDEBAR_KEY) === 'collapsed'
  } catch {
    return false
  }
}

function SidebarNav({
  portal,
  collapsed,
  onNavigate,
}: {
  portal: Portal
  collapsed: boolean
  onNavigate?: () => void
}) {
  const items = visibleNav(portal, usePermissions())
  return (
    <nav aria-label={`${portal.label} navigation`} className="flex flex-col gap-1">
      {items.map((item) => {
        const Icon = item.nav?.icon
        const link = (
          <NavLink
            to={item.href}
            end={item.path === ''}
            onClick={onNavigate}
            className={({ isActive }) =>
              cn(
                'flex h-10 items-center gap-3 rounded-lg px-3 text-sm font-medium transition-colors max-md:h-11',
                'hover:bg-sidebar-accent hover:text-sidebar-accent-foreground',
                'focus-visible:ring-[3px] focus-visible:ring-sidebar-ring/50 focus-visible:outline-none',
                isActive ? 'bg-sidebar-accent font-semibold text-sidebar-accent-foreground' : 'text-sidebar-foreground',
                collapsed && 'justify-center px-0',
              )
            }
          >
            {Icon ? <Icon className="size-4 shrink-0" aria-hidden="true" /> : null}
            <span className={collapsed ? 'sr-only' : undefined}>{item.nav?.label}</span>
          </NavLink>
        )
        return collapsed ? (
          <Tooltip key={item.href}>
            <TooltipTrigger asChild>{link}</TooltipTrigger>
            <TooltipContent side="right">{item.nav?.label}</TooltipContent>
          </Tooltip>
        ) : (
          <div key={item.href}>{link}</div>
        )
      })}
    </nav>
  )
}

interface PortalLayoutProps {
  /** The portal to show, or 'auto' for the user's home portal (used by /me). */
  portal: PortalId | 'auto'
}

/**
 * Shell shared by the attendee, organizer and admin portals: a collapsible sidebar (a sheet on small
 * screens), a top bar with breadcrumbs, theme, notifications and the account menu, and the page.
 */
export function PortalLayout({ portal: portalId }: PortalLayoutProps) {
  const me = useCurrentUser()
  const granted = usePermissions()
  const [collapsed, setCollapsed] = useState(readCollapsed)
  const [mobileOpen, setMobileOpen] = useState(false)

  if (me.isPending) return <LoadingState label="Loading your workspace…" className="mx-auto max-w-3xl p-10" />
  if (me.isError) {
    return (
      <ErrorState error={me.error} retrying={me.isFetching} onRetry={() => void me.refetch()} className="min-h-svh" />
    )
  }

  const portal = portalId === 'auto' ? homePortal(granted) : PORTALS[portalId]

  const toggleCollapsed = () => {
    const next = !collapsed
    setCollapsed(next)
    try {
      localStorage.setItem(SIDEBAR_KEY, next ? 'collapsed' : 'expanded')
    } catch {
      // Not remembered without storage.
    }
  }

  return (
    <div className="flex min-h-svh bg-background">
      <SkipLink />
      <aside
        aria-label="Sidebar"
        className={cn(
          'sticky top-0 hidden h-svh shrink-0 flex-col border-r bg-sidebar text-sidebar-foreground transition-[width] duration-(--duration-normal) md:flex',
          collapsed ? 'w-(--width-sidebar-collapsed)' : 'w-(--width-sidebar)',
        )}
      >
        <div className={cn('flex h-16 items-center px-4', collapsed && 'justify-center px-0')}>
          <Link to={portal.basePath} className="rounded-md">
            <AppLogo iconOnly={collapsed} />
          </Link>
        </div>
        {!collapsed ? (
          <SectionLabel tone="muted" className="px-4 pb-3">
            {portal.label} portal
          </SectionLabel>
        ) : null}
        <ScrollArea className="flex-1 px-2">
          <SidebarNav portal={portal} collapsed={collapsed} />
        </ScrollArea>
        <div className={cn('border-t p-2', collapsed && 'flex justify-center')}>
          <Button
            variant="ghost"
            size={collapsed ? 'icon' : 'sm'}
            className={collapsed ? undefined : 'w-full justify-start'}
            onClick={toggleCollapsed}
            aria-label={collapsed ? 'Expand sidebar' : 'Collapse sidebar'}
          >
            {collapsed ? <PanelLeftOpen aria-hidden="true" /> : <PanelLeftClose aria-hidden="true" />}
            {collapsed ? null : 'Collapse'}
          </Button>
        </div>
      </aside>

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="sticky top-0 z-(--z-header) flex h-16 items-center gap-2 border-b bg-background/90 px-4 backdrop-blur sm:px-6">
          <Sheet open={mobileOpen} onOpenChange={setMobileOpen}>
            <SheetTrigger asChild>
              <Button variant="ghost" size="icon" className="md:hidden" aria-label="Open navigation">
                <Menu aria-hidden="true" />
              </Button>
            </SheetTrigger>
            <SheetContent side="left" className="w-72 bg-sidebar">
              <SheetHeader>
                <SheetTitle>
                  <AppLogo />
                </SheetTitle>
                <SheetDescription>{portal.label} portal</SheetDescription>
              </SheetHeader>
              <div className="px-2">
                <SidebarNav
                  portal={portal}
                  collapsed={false}
                  onNavigate={() => {
                    setMobileOpen(false)
                  }}
                />
              </div>
            </SheetContent>
          </Sheet>
          <AppBreadcrumbs className="hidden min-w-0 sm:block" />
          <div className="ml-auto flex items-center gap-1">
            <ThemeToggle />
            <NotificationsBell />
            <LiveNotifications />
            <UserMenu currentPortal={portal.id} />
          </div>
        </header>
        <main id="main-content" tabIndex={-1} className="flex-1 outline-none">
          <div className="mx-auto flex w-full max-w-(--container-content) flex-col gap-6 p-4 sm:p-6 lg:p-8">
            <Suspense fallback={<LoadingState label="Loading page…" />}>
              <Outlet />
            </Suspense>
          </div>
        </main>
      </div>
    </div>
  )
}
