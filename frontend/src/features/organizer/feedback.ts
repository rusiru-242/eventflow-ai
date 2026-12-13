import { toast } from 'sonner'
import { ApiError } from '@/lib/api-client'
import { describeError } from '@/lib/errors'

export const STALE_MESSAGE = 'This event was changed elsewhere — reload'

/** A 412 (If-Match no longer matches) or 428: someone else saved a newer version first. */
export function isStale(error: unknown): boolean {
  return error instanceof ApiError && (error.status === 412 || error.is('precondition-failed'))
}

/**
 * Shows a failed mutation as a toast. A stale version gets the fixed "changed elsewhere" text and a Reload action
 * (which refetches what the page shows) instead of the API's message.
 */
export function toastMutationError(error: unknown, onReload?: () => void): void {
  if (isStale(error)) {
    toast.error(STALE_MESSAGE, {
      description: 'Reload to see the latest version, then make your change again.',
      ...(onReload ? { action: { label: 'Reload', onClick: onReload } } : {}),
    })
    return
  }
  const { title, detail } = describeError(error)
  toast.error(title, detail ? { description: detail } : undefined)
}

/**
 * Awaits a mutation and toasts the outcome. Use it instead of `mutate(vars, { onSuccess })`: those callbacks are
 * dropped when the calling component unmounts, which happens whenever the change removes the row or panel that
 * started it (a released hold, a deleted line, a venue search that closes once a venue is held).
 */
export async function runMutation<T>(
  mutation: Promise<T>,
  success: string | ((result: T) => string),
  onReload?: () => void,
): Promise<T | undefined> {
  try {
    const result = await mutation
    toast.success(typeof success === 'string' ? success : success(result))
    return result
  } catch (error) {
    toastMutationError(error, onReload)
    return undefined
  }
}
