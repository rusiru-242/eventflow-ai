import { CalendarCheck, Hourglass } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { toast } from 'sonner'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { PageHeader } from '@/components/page-header'
import { Pager } from '@/components/pager'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import {
  useCancelRegistration,
  useLeaveWaitlist,
  useMyRegistrations,
  useMyWaitlist,
} from '@/features/registrations/api'
import { describeError } from '@/lib/errors'
import type { Registration, WaitlistEntry } from '@/lib/api/types'
import { eventWhen } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

const PAGE_SIZE = 20

function hasStarted(startsAt: string | null | undefined): boolean {
  return Boolean(startsAt && Date.parse(startsAt) <= Date.now())
}

/** /app/registrations: the user's registrations (cancel before the start) and waitlist places (leave). */
export function RegistrationsPage() {
  usePageMeta({ title: 'My registrations' })
  return (
    <>
      <PageHeader
        label="Attendee"
        title="My registrations"
        description="Cancel a registration until the event starts; the seat goes to the waitlist."
      />
      <Tabs defaultValue="registrations">
        <TabsList aria-label="Show">
          <TabsTrigger value="registrations">Registrations</TabsTrigger>
          <TabsTrigger value="waitlist">Waitlist</TabsTrigger>
        </TabsList>
        <TabsContent value="registrations" className="mt-4">
          <RegistrationList />
        </TabsContent>
        <TabsContent value="waitlist" className="mt-4">
          <WaitlistList />
        </TabsContent>
      </Tabs>
    </>
  )
}

function When({ event }: { event: Registration['event'] }) {
  if (!event.startsAt) return <span>Date to be announced</span>
  const when = eventWhen(event.startsAt, event.endsAt, event.timeZone)
  return (
    <span className="flex flex-col">
      <span>{when.local}</span>
      {when.viewer ? <span className="text-xs">Your time: {when.viewer}</span> : null}
    </span>
  )
}

function RegistrationList() {
  const [page, setPage] = useState(1)
  const list = useMyRegistrations({ page, pageSize: PAGE_SIZE })
  const cancel = useCancelRegistration()

  if (list.isPending) return <LoadingState label="Loading registrations…" />
  if (list.isError)
    return <ErrorState error={list.error} onRetry={() => void list.refetch()} retrying={list.isFetching} />
  if (list.data.items.length === 0)
    return (
      <EmptyState
        icon={CalendarCheck}
        title="No registrations yet"
        description="Register for an event and it appears here with your ticket."
        action={
          <Button asChild variant="outline" size="sm">
            <Link to="/app/discover">Discover events</Link>
          </Button>
        }
        className="rounded-xl border border-dashed"
      />
    )

  return (
    <div className="flex flex-col gap-4">
      <ul className="flex flex-col divide-y rounded-xl border bg-card">
        {list.data.items.map((registration) => (
          <li key={registration.id} className="flex flex-col gap-3 p-4 md:flex-row md:items-center md:justify-between">
            <div className="flex min-w-0 flex-col gap-1">
              <div className="flex flex-wrap items-center gap-2">
                <Link to={`/events/${registration.event.slug}`} className="font-medium hover:underline">
                  {registration.event.title}
                </Link>
                <StatusBadge domain="registration" status={registration.status} />
              </div>
              <div className="text-sm text-muted-foreground">
                <When event={registration.event} />
                <span>{registration.ticketTypeName}</span>
              </div>
            </div>
            <div className="flex flex-wrap gap-2">
              {registration.ticketId && registration.status === 'Registered' ? (
                <Button asChild variant="outline" size="sm">
                  <Link to={`/app/tickets/${registration.ticketId}`}>Show ticket</Link>
                </Button>
              ) : null}
              {registration.status === 'Registered' && !hasStarted(registration.event.startsAt) ? (
                <ConfirmDialog
                  trigger={
                    <Button variant="ghost" size="sm" disabled={cancel.isPending}>
                      Cancel registration
                    </Button>
                  }
                  title="Cancel this registration?"
                  description={`Your ticket for ${registration.event.title} stops working and the seat goes to the next person on the waitlist.`}
                  confirmLabel="Cancel registration"
                  cancelLabel="Keep it"
                  destructive
                  onConfirm={() => {
                    cancel.mutate(
                      { registrationId: registration.id, eventId: registration.event.id },
                      {
                        onSuccess: () => toast.success('Registration cancelled.'),
                        onError: (error) => toast.error(describeError(error).title),
                      },
                    )
                  }}
                />
              ) : null}
            </div>
          </li>
        ))}
      </ul>
      <Pager
        page={list.data.page}
        totalPages={list.data.totalPages}
        totalCount={list.data.totalCount}
        onPageChange={setPage}
        label="Registration pages"
      />
    </div>
  )
}

function WaitlistList() {
  const [page, setPage] = useState(1)
  const list = useMyWaitlist({ page, pageSize: PAGE_SIZE })
  const leave = useLeaveWaitlist()

  if (list.isPending) return <LoadingState label="Loading waitlist…" />
  if (list.isError)
    return <ErrorState error={list.error} onRetry={() => void list.refetch()} retrying={list.isFetching} />
  if (list.data.items.length === 0)
    return (
      <EmptyState
        icon={Hourglass}
        title="You are not on any waitlist"
        description="When a ticket type sells out you can join its waitlist from the event page."
        className="rounded-xl border border-dashed"
      />
    )

  return (
    <div className="flex flex-col gap-4">
      <ul className="flex flex-col divide-y rounded-xl border bg-card">
        {list.data.items.map((entry: WaitlistEntry) => (
          <li key={entry.id} className="flex flex-col gap-3 p-4 md:flex-row md:items-center md:justify-between">
            <div className="flex min-w-0 flex-col gap-1">
              <Link to={`/events/${entry.event.slug}`} className="font-medium hover:underline">
                {entry.event.title}
              </Link>
              <div className="text-sm text-muted-foreground">
                <When event={entry.event} />
                <span>
                  {entry.ticketTypeName} · place {entry.position}
                </span>
              </div>
            </div>
            <ConfirmDialog
              trigger={
                <Button variant="ghost" size="sm" disabled={leave.isPending}>
                  Leave waitlist
                </Button>
              }
              title="Leave the waitlist?"
              description={`You lose your place for ${entry.event.title}. Joining again puts you at the end.`}
              confirmLabel="Leave waitlist"
              cancelLabel="Stay"
              destructive
              onConfirm={() => {
                leave.mutate(
                  { entryId: entry.id },
                  {
                    onSuccess: () => toast.success('You left the waitlist.'),
                    onError: (error) => toast.error(describeError(error).title),
                  },
                )
              }}
            />
          </li>
        ))}
      </ul>
      <Pager
        page={list.data.page}
        totalPages={list.data.totalPages}
        totalCount={list.data.totalCount}
        onPageChange={setPage}
        label="Waitlist pages"
      />
    </div>
  )
}
