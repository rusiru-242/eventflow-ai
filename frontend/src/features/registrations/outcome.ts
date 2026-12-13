import { ApiError } from '@/lib/api-client'
import type { PublicTicketType } from '@/lib/api/types'

/** What the registration panel says after a register / waitlist attempt. */
export type Outcome =
  | { kind: 'registered'; ticketTypeName: string }
  | { kind: 'waitlisted'; ticketTypeName: string; position: number }
  | { kind: 'already-registered' }
  | { kind: 'already-waitlisted' }
  | { kind: 'sold-out'; ticketType: PublicTicketType }
  | { kind: 'sales-closed' }
  | { kind: 'registration-closed' }
  | { kind: 'own-event' }
  | { kind: 'retryable'; message: string; action: 'register' | 'waitlist' }
  | { kind: 'failed'; message: string }

/** Maps an API error of POST registrations / waitlist to what the page says next. */
export function outcomeFor(error: unknown, ticketType: PublicTicketType, action: 'register' | 'waitlist'): Outcome {
  if (error instanceof ApiError) {
    if (error.is('already-registered')) return { kind: 'already-registered' }
    if (error.is('already-waitlisted')) return { kind: 'already-waitlisted' }
    if (error.is('sold-out')) return { kind: 'sold-out', ticketType }
    if (error.is('sales-closed')) return { kind: 'sales-closed' }
    if (error.is('registration-closed')) return { kind: 'registration-closed' }
    if (error.is('own-event')) return { kind: 'own-event' }
    // Network failure, 5xx or 429: the same attempt (same Idempotency-Key) can safely be sent again.
    if (error.status === undefined || error.status >= 500 || error.status === 429)
      return { kind: 'retryable', message: error.detail ?? error.message, action }
    return { kind: 'failed', message: error.detail ?? error.message }
  }
  return { kind: 'retryable', message: 'Something went wrong. Try again.', action }
}
