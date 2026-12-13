import { useState } from 'react'
import { useParams } from 'react-router-dom'
import { toast } from 'sonner'
import { TextareaField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Facts } from '@/features/admin/ui'
import { usePermission } from '@/features/auth/session'
import { useEvent, useEventHistory, useTicketTypes, useTransitionEvent } from '@/features/events/api'
import { useEventApprovals } from '@/features/organizer/api'
import { toastMutationError } from '@/features/organizer/feedback'
import { useEventReservations } from '@/features/reservations/api'
import { useEventAllocations } from '@/features/resources/api'
import type { EventResponse } from '@/lib/api/types'
import { eventWhen, formatDateTime, formatMoney } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'
import { statusLabel } from '@/lib/statuses'

/** /admin/events/:id: a read-only view of any event; the one action is the administrator's cancellation. */
export function AdminEventPage() {
  const { id = '' } = useParams()
  const event = useEvent(id)
  usePageMeta({ title: event.data?.title ?? 'Event' })

  if (event.isPending) return <LoadingState label="Loading the event…" rows={5} />
  if (event.isError) {
    return (
      <>
        <PageHeader title="Event" />
        <ErrorState error={event.error} onRetry={() => void event.refetch()} />
      </>
    )
  }
  const e = event.data
  return (
    <>
      <PageHeader
        title={e.title}
        description={<StatusBadge domain="event" status={e.status} />}
        actions={<CancelEvent event={e} />}
      />
      <Facts
        rows={[
          ['Category', e.category.name],
          ['When', e.startsAt ? eventWhen(e.startsAt, e.endsAt, e.timeZone).local : 'No dates yet'],
          ['Expected attendance', e.expectedAttendance],
          ['Visibility', e.visibility],
          ['Description', <span className="whitespace-pre-line">{e.description ?? '—'}</span>],
          ...(e.cancellationReason ? ([['Cancellation reason', e.cancellationReason]] as const) : []),
        ]}
      />
      <Tickets event={e} />
      <Bookings event={e} />
      <Approvals eventId={e.id} />
      <History eventId={e.id} />
    </>
  )
}

function CancelEvent({ event }: { event: EventResponse }) {
  const allowed = usePermission('events.update_any')
  const transition = useTransitionEvent()
  const [open, setOpen] = useState(false)
  const [reason, setReason] = useState('')
  if (!allowed || !event.availableTransitions.includes('Cancelled')) return null

  const cancel = async () => {
    try {
      await transition.mutateAsync({
        id: event.id,
        to: 'Cancelled',
        version: event.version,
        ...(reason.trim() ? { reason: reason.trim() } : {}),
      })
      setOpen(false)
      toast.success('Event cancelled. Registered attendees are notified.')
    } catch (error) {
      toastMutationError(error)
    }
  }

  return (
    <>
      <Button
        variant="destructive"
        onClick={() => {
          setOpen(true)
        }}
      >
        Cancel event
      </Button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Cancel this event?</DialogTitle>
            <DialogDescription>
              You are cancelling another person's event. Registrations are cancelled, attendees are notified and
              bookings are released. This cannot be undone.
            </DialogDescription>
          </DialogHeader>
          <TextareaField
            id="admin-cancel-reason"
            label="Reason (optional)"
            value={reason}
            maxLength={500}
            onChange={(e) => {
              setReason(e.target.value)
            }}
          />
          <DialogFooter>
            <Button
              variant="outline"
              onClick={() => {
                setOpen(false)
              }}
            >
              Keep event
            </Button>
            <Button variant="destructive" disabled={transition.isPending} onClick={() => void cancel()}>
              Cancel event
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}

const LIST = 'divide-y rounded-xl border bg-card text-sm'
const ROW = 'flex flex-col gap-1 px-4 py-3 sm:flex-row sm:items-center sm:justify-between'

function Tickets({ event }: { event: EventResponse }) {
  const tickets = useTicketTypes(event.id)
  return (
    <Section title="Ticket types">
      {tickets.isPending ? (
        <LoadingState />
      ) : tickets.isError ? (
        <ErrorState error={tickets.error} onRetry={() => void tickets.refetch()} />
      ) : tickets.data.length === 0 ? (
        <EmptyState title="No ticket types" />
      ) : (
        <ul className={LIST}>
          {tickets.data.map((ticket) => (
            <li key={ticket.id} className={ROW}>
              <span className="font-medium">{ticket.name}</span>
              <span>
                {formatMoney(ticket.price, ticket.currency)} · {ticket.sold} of {ticket.capacity} sold
              </span>
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}

function Bookings({ event }: { event: EventResponse }) {
  const reservations = useEventReservations(event.id)
  const allocations = useEventAllocations(event.id)
  return (
    <Section title="Venue and equipment">
      {reservations.isPending || allocations.isPending ? (
        <LoadingState />
      ) : reservations.isError || allocations.isError ? (
        <ErrorState
          error={reservations.error ?? allocations.error}
          onRetry={() => {
            void reservations.refetch()
            void allocations.refetch()
          }}
        />
      ) : reservations.data.length === 0 && allocations.data.length === 0 ? (
        <EmptyState title="Nothing booked" />
      ) : (
        <ul className={LIST}>
          {reservations.data.map((r) => (
            <li key={r.id} className={ROW}>
              <span>
                <span className="font-medium">{r.venueName}</span> · {formatDateTime(r.from, event.timeZone)}
              </span>
              <StatusBadge domain="booking" status={r.status} />
            </li>
          ))}
          {allocations.data.map((a) => (
            <li key={a.id} className={ROW}>
              <span>
                <span className="font-medium">{a.equipmentName}</span> × {a.quantity}
              </span>
              <StatusBadge domain="booking" status={a.status} />
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}

function Approvals({ eventId }: { eventId: string }) {
  const approvals = useEventApprovals(eventId)
  return (
    <Section title="Approvals">
      {approvals.isPending ? (
        <LoadingState />
      ) : approvals.isError ? (
        <ErrorState error={approvals.error} onRetry={() => void approvals.refetch()} />
      ) : approvals.data.length === 0 ? (
        <EmptyState title="Never submitted for approval" />
      ) : (
        <ul className={LIST}>
          {approvals.data.map(({ request: a, decisions }) => (
            <li key={a.id} className={ROW}>
              <span>
                Requested {formatDateTime(a.requestedAt, 'UTC')} UTC · {decisions.length} decision(s)
              </span>
              <span className="font-medium">{statusLabel(a.status)}</span>
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}

function History({ eventId }: { eventId: string }) {
  const history = useEventHistory(eventId)
  return (
    <Section title="History">
      {history.isPending ? (
        <LoadingState />
      ) : history.isError ? (
        <ErrorState error={history.error} onRetry={() => void history.refetch()} />
      ) : (
        <ul className={LIST}>
          {history.data.map((entry) => (
            <li key={`${entry.changedAt}-${entry.toStatus}`} className={ROW}>
              <span>
                {statusLabel(entry.toStatus)}
                {entry.reason ? ` — ${entry.reason}` : ''}
              </span>
              <span className="text-muted-foreground">{formatDateTime(entry.changedAt, 'UTC')} UTC</span>
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}
