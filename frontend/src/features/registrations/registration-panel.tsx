import { CheckCircle2, Clock, Info, Loader2, RefreshCw, Ticket } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { useJoinWaitlist, useRegister, type SeatVariables } from '@/features/registrations/api'
import { outcomeFor, type Outcome } from '@/features/registrations/outcome'
import type { PublicEvent, PublicTicketType } from '@/lib/api/types'
import { formatDateTime, formatMoney } from '@/lib/dates'
import { useAuthStore } from '@/stores/auth-store'

function Notice({ tone, children }: { tone: 'success' | 'info' | 'danger'; children: ReactNode }) {
  const styles = {
    success: 'border-status-success bg-status-success text-status-success-foreground',
    info: 'border-status-info bg-status-info text-status-info-foreground',
    danger: 'border-status-danger bg-status-danger text-status-danger-foreground',
  }[tone]
  const Icon = tone === 'success' ? CheckCircle2 : Info
  return (
    <div role={tone === 'danger' ? 'alert' : 'status'} className={`flex gap-3 rounded-lg border p-4 text-sm ${styles}`}>
      <Icon className="mt-0.5 size-4 shrink-0" aria-hidden="true" />
      <div className="flex flex-col gap-2">{children}</div>
    </div>
  )
}

function salesNote(ticketType: PublicTicketType, timeZone: string): string | null {
  if (ticketType.salesOpen) return null
  const now = Date.now()
  if (ticketType.salesStartsAt && Date.parse(ticketType.salesStartsAt) > now)
    return `Sales open ${formatDateTime(ticketType.salesStartsAt, timeZone)}`
  return 'Sales closed'
}

/**
 * Ticket types of a published event and the registration flow. Each click on Register (or Join waitlist) is a new
 * attempt with a new Idempotency-Key; "Try again" after a network or server error resends the same attempt with
 * the same key, so a request that did reach the API is never applied twice.
 */
export function RegistrationPanel({ event }: { event: PublicEvent }) {
  const status = useAuthStore((state) => state.status)
  const location = useLocation()
  const register = useRegister()
  const waitlist = useJoinWaitlist()
  const [attempt, setAttempt] = useState<{ variables: SeatVariables; ticketType: PublicTicketType } | null>(null)
  const [outcome, setOutcome] = useState<Outcome | null>(null)
  const busy = register.isPending || waitlist.isPending

  const send = (action: 'register' | 'waitlist', variables: SeatVariables, ticketType: PublicTicketType) => {
    setAttempt({ variables, ticketType })
    setOutcome(null)
    const mutation = action === 'register' ? register : waitlist
    mutation.mutate(variables, {
      onSuccess: (result) => {
        setOutcome(
          action === 'register'
            ? { kind: 'registered', ticketTypeName: ticketType.name }
            : {
                kind: 'waitlisted',
                ticketTypeName: ticketType.name,
                position: 'position' in result ? result.position : 0,
              },
        )
      },
      onError: (error) => {
        setOutcome(outcomeFor(error, ticketType, action))
      },
    })
  }

  // A new attempt: a new variables object, so idempotencyKeyFor() gives it a new key.
  const start = (action: 'register' | 'waitlist', ticketType: PublicTicketType) => {
    send(action, { eventId: event.id, ticketTypeId: ticketType.id }, ticketType)
  }

  const returnTo = `${location.pathname}${location.search}`
  const signInHref = `/login?returnTo=${encodeURIComponent(returnTo)}`

  if (event.ticketTypes.length === 0) {
    return <p className="text-sm text-muted-foreground">Registration has not opened yet: no tickets are on sale.</p>
  }

  return (
    <div className="flex flex-col gap-4">
      <ul className="flex flex-col gap-3" aria-label="Tickets">
        {event.ticketTypes.map((ticketType) => {
          const note = salesNote(ticketType, event.timeZone)
          const pendingHere = busy && attempt?.ticketType.id === ticketType.id
          return (
            <li
              key={ticketType.id}
              className="flex flex-col gap-3 rounded-lg border bg-background p-4 sm:flex-row sm:items-center sm:justify-between"
            >
              <div className="flex flex-col gap-1">
                <p className="font-medium">{ticketType.name}</p>
                <p className="text-lg font-semibold">{formatMoney(ticketType.price, ticketType.currency)}</p>
                <div className="flex flex-wrap gap-2 text-xs">
                  {ticketType.soldOut ? (
                    <Badge variant="outline">Sold out</Badge>
                  ) : (
                    <Badge variant="secondary">
                      {ticketType.remaining} {ticketType.remaining === 1 ? 'seat' : 'seats'} left
                    </Badge>
                  )}
                  {note ? (
                    <span className="inline-flex items-center gap-1 text-muted-foreground">
                      <Clock className="size-3.5" aria-hidden="true" />
                      {note}
                    </span>
                  ) : null}
                  {ticketType.salesOpen && ticketType.salesEndsAt ? (
                    <span className="text-muted-foreground">
                      Sales close {formatDateTime(ticketType.salesEndsAt, event.timeZone)}
                    </span>
                  ) : null}
                </div>
              </div>
              {status !== 'authenticated' ? (
                <Button asChild disabled={status === 'unknown'}>
                  <Link to={signInHref}>
                    {ticketType.soldOut ? 'Sign in to join the waitlist' : 'Sign in to register'}
                  </Link>
                </Button>
              ) : !ticketType.salesOpen ? (
                <Button disabled>{note ?? 'Sales closed'}</Button>
              ) : ticketType.soldOut ? (
                <Button
                  variant="outline"
                  disabled={busy}
                  onClick={() => {
                    start('waitlist', ticketType)
                  }}
                >
                  {pendingHere ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
                  Join the waitlist
                </Button>
              ) : (
                <Button
                  disabled={busy}
                  onClick={() => {
                    start('register', ticketType)
                  }}
                >
                  {pendingHere ? (
                    <Loader2 className="animate-spin" aria-hidden="true" />
                  ) : (
                    <Ticket aria-hidden="true" />
                  )}
                  Register
                </Button>
              )}
            </li>
          )
        })}
      </ul>

      <div aria-live="polite">
        {outcome ? (
          <OutcomeNotice
            outcome={outcome}
            busy={busy}
            onRetry={(action) => {
              if (attempt) send(action, attempt.variables, attempt.ticketType)
            }}
            onJoinWaitlist={(ticketType) => {
              start('waitlist', ticketType)
            }}
          />
        ) : null}
      </div>
    </div>
  )
}

function OutcomeNotice({
  outcome,
  busy,
  onRetry,
  onJoinWaitlist,
}: {
  outcome: Outcome
  busy: boolean
  onRetry: (action: 'register' | 'waitlist') => void
  onJoinWaitlist: (ticketType: PublicTicketType) => void
}) {
  switch (outcome.kind) {
    case 'registered':
      return (
        <Notice tone="success">
          <p className="font-medium">You are registered ({outcome.ticketTypeName}).</p>
          <p>Your ticket and its QR code are ready.</p>
          <Link to="/app/tickets" className="font-medium underline underline-offset-4">
            Go to my tickets
          </Link>
        </Notice>
      )
    case 'waitlisted':
      return (
        <Notice tone="success">
          <p className="font-medium">You are on the waitlist ({outcome.ticketTypeName}).</p>
          <p>
            {outcome.position > 0 ? `Your place: ${String(outcome.position)}. ` : ''}If a seat opens up you get it
            automatically and we notify you.
          </p>
          <Link to="/app/registrations" className="font-medium underline underline-offset-4">
            See my registrations
          </Link>
        </Notice>
      )
    case 'already-registered':
      return (
        <Notice tone="info">
          <p>You are already registered for this event.</p>
          <Link to="/app/registrations" className="font-medium underline underline-offset-4">
            See my registrations
          </Link>
        </Notice>
      )
    case 'already-waitlisted':
      return (
        <Notice tone="info">
          <p>You are already on the waitlist for this event.</p>
          <Link to="/app/registrations" className="font-medium underline underline-offset-4">
            See my registrations
          </Link>
        </Notice>
      )
    case 'sold-out':
      return (
        <Notice tone="info">
          <p>The last seat was just taken. You can join the waitlist instead.</p>
          <div>
            <Button
              size="sm"
              variant="outline"
              disabled={busy}
              onClick={() => {
                onJoinWaitlist(outcome.ticketType)
              }}
            >
              Join the waitlist
            </Button>
          </div>
        </Notice>
      )
    case 'sales-closed':
      return (
        <Notice tone="info">
          <p>Sales for this ticket type are closed.</p>
        </Notice>
      )
    case 'registration-closed':
      return (
        <Notice tone="info">
          <p>Registration for this event has closed.</p>
        </Notice>
      )
    case 'own-event':
      return (
        <Notice tone="info">
          <p>You organize this event, so you cannot register for it.</p>
        </Notice>
      )
    case 'retryable':
      return (
        <Notice tone="danger">
          <p>{outcome.message}</p>
          <div>
            <Button
              size="sm"
              variant="outline"
              disabled={busy}
              onClick={() => {
                onRetry(outcome.action)
              }}
            >
              <RefreshCw aria-hidden="true" />
              Try again
            </Button>
          </div>
        </Notice>
      )
    case 'failed':
      return (
        <Notice tone="danger">
          <p>{outcome.message}</p>
        </Notice>
      )
  }
}
