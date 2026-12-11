import { ApiError } from '@/lib/api-client'

const MAX_DETAIL = 300

/** The user-facing text of an error. ProblemDetails title/detail are shown as plain text, length-capped. */
export function describeError(error: unknown): { title: string; detail?: string } {
  if (error instanceof ApiError) {
    const detail = error.detail ? error.detail.slice(0, MAX_DETAIL) : undefined
    return detail ? { title: error.message, detail } : { title: error.message }
  }
  return { title: 'Something went wrong. Try again.' }
}
