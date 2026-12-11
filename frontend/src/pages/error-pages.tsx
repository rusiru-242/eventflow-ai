import { FileQuestion, ShieldAlert, TriangleAlert, type LucideIcon } from 'lucide-react'
import type { ReactNode } from 'react'
import { isRouteErrorResponse, Link, useRouteError } from 'react-router-dom'
import { AppLogo } from '@/components/app-logo'
import { Button } from '@/components/ui/button'
import { useAuthStore } from '@/stores/auth-store'

interface StatusPageProps {
  code: string
  title: string
  description: ReactNode
  icon: LucideIcon
  actions?: ReactNode
}

function StatusPage({ code, title, description, icon: Icon, actions }: StatusPageProps) {
  return (
    <div className="flex min-h-[60svh] flex-col items-center justify-center gap-6 px-6 py-16 text-center">
      <span className="flex size-16 items-center justify-center rounded-2xl bg-accent text-accent-foreground">
        <Icon className="size-8" aria-hidden="true" />
      </span>
      <div className="flex max-w-lg flex-col gap-2">
        <p className="font-mono text-sm text-muted-foreground">{code}</p>
        <h1 className="text-3xl font-semibold tracking-tight">{title}</h1>
        <div className="text-muted-foreground">{description}</div>
      </div>
      {actions ? <div className="flex flex-wrap justify-center gap-2">{actions}</div> : null}
    </div>
  )
}

function HomeButton() {
  const signedIn = useAuthStore((state) => state.status === 'authenticated')
  return (
    <Button asChild>
      <Link to={signedIn ? '/portal' : '/'}>{signedIn ? 'Go to my portal' : 'Go to the home page'}</Link>
    </Button>
  )
}

/** 403: signed in, but without the permission this page needs. */
export function ForbiddenPage() {
  return (
    <StatusPage
      code="403"
      icon={ShieldAlert}
      title="You don't have access to this page"
      description="Your account does not have the permission this page needs. If you think it should, ask an administrator."
      actions={<HomeButton />}
    />
  )
}

/** 404 for any unknown URL. */
export function NotFoundPage() {
  return (
    <StatusPage
      code="404"
      icon={FileQuestion}
      title="Page not found"
      description="The address may be mistyped, or the page has moved."
      actions={<HomeButton />}
    />
  )
}

/** Top-level error boundary: unexpected render errors and failed chunk loads. Never shows a stack trace. */
export function RouteErrorPage() {
  const error = useRouteError()
  const notFound = isRouteErrorResponse(error) && error.status === 404
  if (notFound) return <NotFoundPage />
  return (
    <div className="min-h-svh">
      <div className="p-6">
        <AppLogo />
      </div>
      <StatusPage
        code="Error"
        icon={TriangleAlert}
        title="Something went wrong"
        description="The page could not be shown. Reloading usually fixes this, for example after an update."
        actions={
          <>
            <Button
              onClick={() => {
                window.location.reload()
              }}
            >
              Reload
            </Button>
            <Button asChild variant="outline">
              <Link to="/">Home page</Link>
            </Button>
          </>
        }
      />
    </div>
  )
}
