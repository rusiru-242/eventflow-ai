import type { FieldValues, Path, UseFormSetError } from 'react-hook-form'
import { ApiError } from '@/lib/api-client'

/**
 * Shows an API error on the form: validation errors on their fields (the API uses camelCase keys, like the
 * form) and anything else as a form-level message.
 */
export function applyApiError<T extends FieldValues>(
  error: unknown,
  setError: UseFormSetError<T>,
  fields: readonly Path<T>[],
): void {
  if (!(error instanceof ApiError)) {
    setError('root', { message: 'Something went wrong. Try again.' })
    return
  }

  if (error.status === 429) {
    const wait = error.retryAfterSeconds
      ? ` Try again in ${String(error.retryAfterSeconds)} seconds.`
      : ' Try again later.'
    setError('root', { message: `Too many attempts.${wait}` })
    return
  }

  let unmatched: string | undefined
  for (const [key, messages] of Object.entries(error.fieldErrors)) {
    const field = fields.find((name) => name === key)
    if (field) setError(field, { message: messages[0] })
    else unmatched ??= messages[0]
  }

  if (unmatched || Object.keys(error.fieldErrors).length === 0) {
    setError('root', { message: unmatched ?? error.message })
  }
}
