import { Menu } from 'lucide-react'
import { Suspense, useState } from 'react'
import { Link, NavLink, Outlet } from 'react-router-dom'
import { PUBLIC_NAV } from '@/app/navigation'
import { AppLogo } from '@/components/app-logo'
import { SkipLink } from '@/components/skip-link'
import { LoadingState } from '@/components/states'
import { ThemeToggle } from '@/components/theme-toggle'
import { Button } from '@/components/ui/button'
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle, SheetTrigger } from '@/components/ui/sheet'
import { UserMenu } from '@/features/auth/user-menu'
import { cn } from '@/lib/utils'
import { useAuthStore } from '@/stores/auth-store'

function navClass({ isActive }: { isActive: boolean }) {
  return cn(
    'rounded-md px-3 py-2 text-sm font-medium transition-colors hover:bg-accent hover:text-accent-foreground',
    isActive ? 'text-foreground' : 'text-muted-foreground',
  )
}

function AccountActions() {
  const status = useAuthStore((state) => state.status)
  if (status === 'authenticated') return <UserMenu />
  if (status === 'unknown') return null
  return (
    <div className="flex items-center gap-2">
      <Button asChild variant="ghost" size="sm">
        <Link to="/login">Sign in</Link>
      </Button>
      <Button asChild size="sm">
        <Link to="/register">Register</Link>
      </Button>
    </div>
  )
}

/** Public site: top navigation (a sheet on small screens), the page, and the footer. */
export function PublicLayout() {
  const [menuOpen, setMenuOpen] = useState(false)

  return (
    <div className="flex min-h-svh flex-col">
      <SkipLink />
      <header className="sticky top-0 z-(--z-header) border-b bg-background/90 backdrop-blur">
        <div className="mx-auto flex h-16 max-w-(--container-content) items-center gap-4 px-4 sm:px-6">
          <Link to="/" className="rounded-md">
            <AppLogo />
          </Link>
          <nav aria-label="Main" className="hidden flex-1 items-center gap-1 md:flex">
            {PUBLIC_NAV.map((item) => (
              <NavLink key={item.href} to={item.href} end={item.href === '/'} className={navClass}>
                {item.label}
              </NavLink>
            ))}
          </nav>
          <div className="ml-auto flex items-center gap-1">
            <ThemeToggle />
            <div className="hidden md:block">
              <AccountActions />
            </div>
            <Sheet open={menuOpen} onOpenChange={setMenuOpen}>
              <SheetTrigger asChild>
                <Button variant="ghost" size="icon" className="md:hidden" aria-label="Open menu">
                  <Menu aria-hidden="true" />
                </Button>
              </SheetTrigger>
              <SheetContent side="right" className="w-72">
                <SheetHeader>
                  <SheetTitle>Menu</SheetTitle>
                  <SheetDescription className="sr-only">Site navigation</SheetDescription>
                </SheetHeader>
                <nav aria-label="Mobile" className="flex flex-col gap-1 px-4">
                  {PUBLIC_NAV.map((item) => (
                    <NavLink
                      key={item.href}
                      to={item.href}
                      end={item.href === '/'}
                      className={navClass}
                      onClick={() => {
                        setMenuOpen(false)
                      }}
                    >
                      {item.label}
                    </NavLink>
                  ))}
                </nav>
                <div className="px-4">
                  <AccountActions />
                </div>
              </SheetContent>
            </Sheet>
          </div>
        </div>
      </header>

      <main id="main-content" tabIndex={-1} className="flex-1 outline-none">
        <Suspense fallback={<LoadingState label="Loading page…" className="mx-auto max-w-3xl p-10" />}>
          <Outlet />
        </Suspense>
      </main>

      <footer className="border-t">
        <div className="mx-auto flex max-w-(--container-content) flex-col gap-4 px-4 py-8 text-sm text-muted-foreground sm:flex-row sm:items-center sm:justify-between sm:px-6">
          <AppLogo className="text-foreground" />
          <nav aria-label="Footer" className="flex flex-wrap gap-4">
            {PUBLIC_NAV.slice(1).map((item) => (
              <Link key={item.href} to={item.href} className="hover:text-foreground">
                {item.label}
              </Link>
            ))}
          </nav>
          <p>© {new Date().getFullYear()} EventFlow AI</p>
        </div>
      </footer>
    </div>
  )
}
