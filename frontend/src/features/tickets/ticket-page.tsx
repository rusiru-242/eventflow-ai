import { ArrowLeft, CalendarPlus, WifiOff } from 'lucide-react'
import { Link, useParams } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { useMyTickets } from '@/features/registrations/api'
import { downloadIcs } from '@/features/tickets/ics'
import { QrCode } from '@/features/tickets/qr-code'
import { useTicketQr } from '@/features/tickets/api'
import { ApiError } from '@/lib/api-client'
import type { Ticket } from '@/lib/api/types'
import { eventWhen } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

/** Large enough for the tickets of one user; the ticket page finds its event details here. */
const LOOKUP_PAGE_SIZE = 100

/**
 * /app/tickets/:id: the ticket's QR code, drawn on the device from the signed payload. The payload stays in memory
 * (the query cache): never in storage. If a refetch fails (offline at the door) the last code loaded stays visible.
 */
export function TicketPage() {
  usePageMeta({ title: 'Ticket' })
  const { id } = useParams<{ id: string }>()
  const tickets = useMyTickets({ page: 1, pageSize: LOOKUP_PAGE_SIZE })
  const ticket = tickets.data?.items.find((item) => item.id === id)
  const qr = useTicketQr(ticket?.status === 'Valid' ? id : undefined)

  const back = (
    <Button asChild variant="ghost" size="sm" className="-ml-2 self-start">
      <Link to="/app/tickets">
        <ArrowLeft aria-hidden="true" />
        My tickets
      </Link>
    </Button>
  )

  if (tickets.isPending) return <LoadingState label="Loading ticket…" />
  if (tickets.isError)
    return <ErrorState error={tickets.error} onRetry={() => void tickets.refetch()} retrying={tickets.isFetching} />
  if (!ticket)
    return (
      <>
        {back}
        <EmptyState
          title="Ticket not found"
          description="It is not one of your tickets."
          className="rounded-xl border border-dashed"
        />
      </>
    )

  return (
    <>
      {back}
      <PageHeader title={ticket.event.title} description={<TicketWhen ticket={ticket} />} />
      <div className="grid gap-6 md:grid-cols-[minmax(0,360px)_1fr]">
        <section
          aria-label="QR code"
          className="flex flex-col items-center gap-4 rounded-xl border bg-card p-6 shadow-card"
        >
          {ticket.status !== 'Valid' ? (
            <EmptyState
              title={ticket.status === 'Used' ? 'This ticket has been used' : 'This ticket was cancelled'}
              description="It no longer opens the door, so no QR code is shown."
            />
          ) : qr.data ? (
            <>
              <QrCode
                value={qr.data.payload}
                label={`QR code for your ${ticket.ticketTypeName} ticket to ${ticket.event.title}`}
                className="w-full max-w-72 rounded-lg"
              />
              {qr.isError ? (
                <p role="status" className="flex items-center gap-2 text-sm text-muted-foreground">
                  <WifiOff className="size-4" aria-hidden="true" />
                  Offline: showing the code loaded earlier.
                </p>
              ) : (
                <p className="text-center text-sm text-muted-foreground">Show this code at the entrance.</p>
              )}
            </>
          ) : qr.isError ? (
            qr.error instanceof ApiError && qr.error.is('ticket-not-valid') ? (
              <EmptyState title="This ticket is no longer valid" description="It may have been cancelled." />
            ) : (
              <ErrorState error={qr.error} onRetry={() => void qr.refetch()} retrying={qr.isFetching} />
            )
          ) : (
            <LoadingState label="Loading QR code…" rows={4} className="w-full" />
          )}
        </section>
        <section
          aria-label="Ticket details"
          className="flex h-fit flex-col gap-4 rounded-xl border bg-card p-6 shadow-card"
        >
          <dl className="grid grid-cols-[max-content_1fr] gap-x-6 gap-y-3 text-sm">
            <dt className="text-muted-foreground">Status</dt>
            <dd>
              <StatusBadge domain="ticket" status={ticket.status} />
            </dd>
            <dt className="text-muted-foreground">Ticket</dt>
            <dd>{ticket.ticketTypeName}</dd>
            <dt className="text-muted-foreground">Event page</dt>
            <dd>
              <Link to={`/events/${ticket.event.slug}`} className="text-primary underline-offset-4 hover:underline">
                {ticket.event.title}
              </Link>
            </dd>
          </dl>
          {ticket.event.startsAt ? (
            <Button
              variant="outline"
              className="self-start"
              onClick={() => {
                downloadIcs({
                  uid: ticket.id,
                  title: ticket.event.title,
                  startsAt: ticket.event.startsAt ?? '',
                  endsAt: ticket.event.endsAt,
                  description: `Your ${ticket.ticketTypeName} ticket. Open EventFlow AI to show its QR code.`,
                  url: `${window.location.origin}/events/${ticket.event.slug}`,
                })
              }}
            >
              <CalendarPlus aria-hidden="true" />
              Add to calendar (.ics)
            </Button>
          ) : null}
        </section>
      </div>
    </>
  )
}

function TicketWhen({ ticket }: { ticket: Ticket }) {
  if (!ticket.event.startsAt) return <>Date to be announced</>
  const when = eventWhen(ticket.event.startsAt, ticket.event.endsAt, ticket.event.timeZone)
  return (
    <span className="flex flex-col">
      <span>{when.local}</span>
      {when.viewer ? <span>Your time: {when.viewer}</span> : null}
    </span>
  )
}
