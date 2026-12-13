import { Ticket } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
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
      <PageHeader title="My tickets" description="Open a ticket to show its QR code at the entrance." />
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
          <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {tickets.data.items.map((ticket) => {
              const when = ticket.event.startsAt
                ? eventWhen(ticket.event.startsAt, ticket.event.endsAt, ticket.event.timeZone)
                : null
              return (
                <li key={ticket.id} className="flex flex-col gap-3 rounded-xl border bg-card p-5 shadow-card">
                  <div className="flex items-center justify-between gap-2">
                    <Ticket className="size-5 text-primary" aria-hidden="true" />
                    <StatusBadge domain="ticket" status={ticket.status} />
                  </div>
                  <h2 className="font-semibold">{ticket.event.title}</h2>
                  <p className="text-sm text-muted-foreground">
                    {when?.local ?? 'Date to be announced'}
                    <br />
                    {ticket.ticketTypeName}
                  </p>
                  <Button
                    asChild
                    variant={ticket.status === 'Valid' ? 'default' : 'outline'}
                    size="sm"
                    className="mt-auto self-start"
                  >
                    <Link to={`/app/tickets/${ticket.id}`}>
                      {ticket.status === 'Valid' ? 'Show QR code' : 'Details'}
                    </Link>
                  </Button>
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
