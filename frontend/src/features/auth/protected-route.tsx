import { Loader2 } from 'lucide-react'
import { Navigate, Outlet, useLocation } from 'react-router-dom'
import { useAuthStore } from '@/stores/auth-store'

/**
 * Renders child routes only for a signed-in user. This is a convenience for the UI: the API enforces
 * authentication and permissions on every request.
 */
export function ProtectedRoute() {
  const status = useAuthStore((state) => state.status)
  const location = useLocation()

  if (status === 'unknown') {
    return (
      <main className="flex min-h-svh items-center justify-center">
        <p role="status" className="flex items-center gap-2 text-muted-foreground">
          <Loader2 className="animate-spin" aria-hidden="true" />
          Loading your session…
        </p>
      </main>
    )
  }

  if (status === 'anonymous') {
    const returnTo = encodeURIComponent(`${location.pathname}${location.search}`)
    return <Navigate to={`/login?returnTo=${returnTo}`} replace />
  }

  return <Outlet />
}
