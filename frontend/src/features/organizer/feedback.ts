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
