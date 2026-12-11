import type { ReactNode } from 'react'
import { Navigate, Outlet } from 'react-router-dom'
import { homePortal } from '@/app/navigation'
import { ErrorState, LoadingState } from '@/components/states'
import { useCurrentUser, usePermissions } from '@/features/auth/session'
import { hasAnyPermission } from '@/lib/permissions'
import { ForbiddenPage } from '@/pages/error-pages'

interface RequirePermissionsProps {
  /** At least one of these (none = any signed-in user). */
  anyOf?: readonly string[] | undefined
  children?: ReactNode
}

/**
 * Renders the route only for users with the permission, otherwise the 403 page (the URL stays, so the user
 * sees what they asked for). Must sit inside the authentication guard. UI convenience: the API enforces.
 */
export function RequirePermissions({ anyOf, children }: RequirePermissionsProps) {
  const me = useCurrentUser()
  const granted = usePermissions()

  if (!anyOf || anyOf.length === 0) return children ?? <Outlet />
  if (me.isPending) return <LoadingState label="Checking your access…" />
  if (me.isError) return <ErrorState error={me.error} onRetry={() => void me.refetch()} retrying={me.isFetching} />
  if (!hasAnyPermission(granted, anyOf)) return <ForbiddenPage />
  return children ?? <Outlet />
}

/** /portal: sends a signed-in user to their home portal (admin staff, organizer, or attendee). */
export function HomePortalRedirect() {
  const me = useCurrentUser()
  const granted = usePermissions()
  if (me.isPending) return <LoadingState label="Opening your portal…" className="mx-auto max-w-3xl p-10" />
  if (me.isError) return <ErrorState error={me.error} onRetry={() => void me.refetch()} retrying={me.isFetching} />
  return <Navigate to={homePortal(granted).basePath} replace />
}
