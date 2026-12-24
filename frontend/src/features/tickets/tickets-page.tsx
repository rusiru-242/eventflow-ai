import { Ticket } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { ArrowUpRightIcon } from '@/components/editorial'
import { PageHeader } from '@/components/page-header'
import { Pager } from '@/components/pager'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { useMyTickets } from '@/features/registrations/api'
import { eventWhen } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

const PAGE_SIZE = 20

/** /app/tickets: every ticket of the user; a valid one opens its QR code. */
export function TicketsPage() {
  usePageMeta({ title: 'My tickets' })
  const [page, setPage] = useState(1)
  const tickets = useMyTickets({ page, pageSize: PAGE_SIZE })

  return (
    <>
      <PageHeader
        label="Attendee wallet"
        title="My tickets"
        description="Open a ticket to show its QR code at the entrance."
      />
      {tickets.isPending ? (
        <LoadingState label="Loading tickets…" />
      ) : tickets.isError ? (
        <ErrorState error={tickets.error} onRetry={() => void tickets.refetch()} retrying={tickets.isFetching} />
      ) : tickets.data.items.length === 0 ? (
        <EmptyState
          icon={Ticket}
          title="No tickets yet"
          description="Every registration comes with a ticket."
          action={
            <Button asChild variant="outline" size="sm">
              <Link to="/app/discover">Discover events</Link>
            </Button>
          }
          className="rounded-xl border border-dashed"
        />
      ) : (
        <>
          <ul className="grid gap-5 lg:grid-cols-2">
            {tickets.data.items.map((ticket) => {
              const when = ticket.event.startsAt
                ? eventWhen(ticket.event.startsAt, ticket.event.endsAt, ticket.event.timeZone)
                : null
              return (
                <li
                  key={ticket.id}
                  className="grid overflow-hidden rounded-xl border bg-tint text-tint-foreground sm:grid-cols-[1fr_auto]"
                >
                  <div className="flex flex-col gap-3 p-5">
                    <div className="flex items-center justify-between gap-2">
                      <StatusBadge domain="ticket" status={ticket.status} />
                      <Ticket className="size-5 text-primary" aria-hidden="true" />
                    </div>
                    <h2 className="text-xl font-bold tracking-[-0.025em]">{ticket.event.title}</h2>
                    <p className="text-sm text-muted-foreground">
                      <span className="font-mono text-xs tracking-wide text-primary uppercase">
                        {when?.local ?? 'Date to be announced'}
                      </span>
                      <br />
                      {ticket.ticketTypeName}
                    </p>
                  </div>
                  <div className="flex items-center justify-center border-t border-dashed p-5 sm:min-w-44 sm:border-t-0 sm:border-l">
                    <Button
                      asChild
                      variant={ticket.status === 'Valid' ? 'default' : 'outline'}
                      size="sm"
                      className="group"
                    >
                      <Link to={`/app/tickets/${ticket.id}`}>
                        {ticket.status === 'Valid' ? 'Show QR code' : 'Details'}
                        <ArrowUpRightIcon />
                      </Link>
                    </Button>
                  </div>
                </li>
              )
            })}
          </ul>
          <Pager
            page={tickets.data.page}
            totalPages={tickets.data.totalPages}
            totalCount={tickets.data.totalCount}
            onPageChange={setPage}
            label="Ticket pages"
          />
        </>
      )}
    </>
  )
}
