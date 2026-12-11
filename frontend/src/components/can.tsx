import type { ReactNode } from 'react'
import { usePermission } from '@/features/auth/session'

interface CanProps {
  /** One permission, or a list of which the user needs at least one. */
  permission: string | readonly string[]
  children: ReactNode
  fallback?: ReactNode
}

/** Renders `children` only for users with the permission. Hides UI only; the API still enforces it. */
export function Can({ permission, children, fallback = null }: CanProps) {
  return usePermission(permission) ? children : fallback
}
