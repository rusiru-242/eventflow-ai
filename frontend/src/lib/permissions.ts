/**
 * Permission checks for the UI. They only decide what to show: the API enforces every permission on every
 * request, so hiding something here is a convenience, never security.
 */
export type PermissionSet = ReadonlySet<string>

export function toPermissionSet(permissions: readonly string[] | undefined): PermissionSet {
  return new Set(permissions ?? [])
}

/** True when no permission is required, or the user holds at least one of `anyOf`. */
export function hasAnyPermission(granted: PermissionSet, anyOf: readonly string[] | undefined): boolean {
  if (!anyOf || anyOf.length === 0) return true
  return anyOf.some((permission) => granted.has(permission))
}
