import { Menu } from 'lucide-react'
import { Suspense, useState } from 'react'
import { Link, NavLink, Outlet } from 'react-router-dom'
import { PUBLIC_NAV } from '@/app/navigation'
import { AppLogo } from '@/components/app-logo'
import { ArrowUpRightIcon, SectionLabel } from '@/components/editorial'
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
    'relative inline-flex min-h-10 items-center px-2 text-sm lg:px-3 font-medium transition-colors hover:text-foreground max-md:min-h-11',
    'after:absolute after:inset-x-3 after:-bottom-px after:h-0.5 after:rounded-full after:bg-primary after:opacity-0 after:transition-opacity',
    isActive ? 'font-semibold text-primary after:opacity-100' : 'text-muted-foreground',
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
      <Button asChild size="sm" className="group">
        <Link to="/register">
          Register
          <ArrowUpRightIcon />
        </Link>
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
      <header className="sticky top-0 z-(--z-header) border-b bg-background/95 backdrop-blur">
        <div className="mx-auto flex h-16 max-w-(--container-content) items-center gap-3 px-4 sm:px-6 lg:gap-6 lg:px-10">
          <Link to="/" className="rounded-md">
            <AppLogo />
          </Link>
          <nav aria-label="Main" className="hidden min-w-0 flex-1 items-center md:flex lg:gap-1">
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

      <footer className="bg-ink text-ink-foreground">
        <div className="mx-auto grid max-w-(--container-content) gap-10 px-4 py-12 text-sm sm:px-6 md:grid-cols-[1.4fr_1fr_1fr] lg:px-10">
          <div className="flex flex-col gap-3">
            <AppLogo onInk />
            <p className="max-w-xs text-ink-muted">
              AI proposes, people approve. Event planning, budgets and QR tickets.
            </p>
          </div>
          <nav aria-label="Footer" className="flex flex-col gap-3">
            <SectionLabel tone="on-ink">Explore</SectionLabel>
            {PUBLIC_NAV.slice(1).map((item) => (
              <Link key={item.href} to={item.href} className="inline-flex min-h-6 w-fit hover:text-ink-accent">
                {item.label}
              </Link>
            ))}
          </nav>
          <div className="flex flex-col gap-3">
            <SectionLabel tone="on-ink">Account</SectionLabel>
            <Link to="/login" className="inline-flex min-h-6 w-fit hover:text-ink-accent">
              Sign in
            </Link>
            <Link to="/register" className="inline-flex min-h-6 w-fit hover:text-ink-accent">
              Register
            </Link>
          </div>
        </div>
        <div className="border-t border-ink-foreground/15">
          <p className="mx-auto max-w-(--container-content) px-4 py-4 font-mono text-xs tracking-wide text-ink-muted sm:px-6 lg:px-10">
            © {new Date().getFullYear()} EventFlow AI
          </p>
        </div>
      </footer>
    </div>
  )
}
