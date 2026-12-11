import { useQuery } from '@tanstack/react-query'
import { useMemo } from 'react'
import { getMe } from '@/features/auth/api'
import { toPermissionSet, hasAnyPermission, type PermissionSet } from '@/lib/permissions'
import { useAuthStore } from '@/stores/auth-store'

export const ME_QUERY_KEY = ['me'] as const

/**
 * The signed-in user (GET /api/v1/me: roles and permissions from the database). Shared by the layouts, the
 * guards and the account page through one cached query.
 */
export function useCurrentUser() {
  const status = useAuthStore((state) => state.status)
  return useQuery({
    queryKey: ME_QUERY_KEY,
    queryFn: ({ signal }) => getMe(signal),
    enabled: status === 'authenticated',
    staleTime: 60_000,
  })
}

/** The current user's permissions; empty while loading or signed out. */
export function usePermissions(): PermissionSet {
  const { data } = useCurrentUser()
  return useMemo(() => toPermissionSet(data?.permissions), [data])
}

/**
 * True when the user holds at least one of the permissions. UI convenience only: the API enforces permissions.
 */
export function usePermission(anyOf: string | readonly string[]): boolean {
  const granted = usePermissions()
  return hasAnyPermission(granted, typeof anyOf === 'string' ? [anyOf] : anyOf)
}
