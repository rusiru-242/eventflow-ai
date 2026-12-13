import { Building2, CalendarX, Loader2, MapPin, Users } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { toast } from 'sonner'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Pager } from '@/components/pager'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { toastMutationError } from '@/features/organizer/feedback'
import { useEventReservations, useHoldVenue, useReleaseReservation } from '@/features/reservations/api'
import { useVenueSearch } from '@/features/venues/api'
import type { Reservation } from '@/lib/api/types'
import { eventWhen, formatMoney, relativeTime } from '@/lib/dates'

const ACTIVE = new Set(['Held', 'Confirmed'])
const PLANNING = new Set(['Draft', 'ChangesRequested', 'PlanningFailed', 'ProposalReady'])
const PAGE_SIZE = 10

export function VenueTab({ event, onReload }: TabProps) {
  const reservations = useEventReservations(event.id)
  const active = reservations.data?.find((r) => ACTIVE.has(r.status))
  const canBook = PLANNING.has(event.status)

  return (
    <div className="flex flex-col gap-8">
      <Section
        title="Reservation"
        description="A hold keeps the venue for you until it expires; the venue's manager confirms it."
      >
        {reservations.isPending ? (
          <LoadingState label="Loading reservations…" rows={1} />
        ) : reservations.isError ? (
          <ErrorState error={reservations.error} onRetry={() => void reservations.refetch()} />
        ) : active ? (
          <ReservationCard
            reservation={active}
            event={event}
            canRelease={canBook || event.status === 'Approved'}
            onReload={onReload}
          />
        ) : (
          <EmptyState
            icon={Building2}
            title="No venue booked"
            description={canBook ? 'Pick one of the available venues below.' : 'This event has no venue reservation.'}
            className="rounded-xl border border-dashed"
          />
        )}
      </Section>
      {canBook && !active && !reservations.isPending ? <VenueSearch event={event} /> : null}
    </div>
  )
}

function ReservationCard({
  reservation,
  event,
  canRelease,
  onReload,
}: {
  reservation: Reservation
  event: TabProps['event']
  canRelease: boolean
  onReload: () => void
}) {
  const release = useReleaseReservation()
  const when = eventWhen(reservation.from, reservation.to, event.timeZone)
  return (
    <div className="flex flex-col gap-3 rounded-xl border bg-card p-5 sm:flex-row sm:items-start sm:justify-between">
      <div className="flex flex-col gap-1">
        <span className="flex flex-wrap items-center gap-2">
          <span className="font-medium">{reservation.venueName}</span>
          <StatusBadge domain="booking" status={reservation.status} />
        </span>
        <span className="text-sm text-muted-foreground">{when.local}</span>
        <span className="text-sm">{formatMoney(reservation.price, reservation.currency)}</span>
        {reservation.status === 'Held' && reservation.holdExpiresAt ? (
          <span className="text-sm text-status-warning-foreground">
            Hold expires {relativeTime(reservation.holdExpiresAt)}; waiting for the venue manager to confirm.
          </span>
        ) : null}
      </div>
      {canRelease ? (
        <ConfirmDialog
          trigger={
            <Button variant="outline" disabled={release.isPending}>
              {release.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
              Release venue
            </Button>
          }
          title={`Release ${reservation.venueName}?`}
          description="The venue becomes available to others for this time. Budget lines for it are not removed."
          confirmLabel="Release"
          destructive
          onConfirm={() => {
            release.mutate(
              { id: reservation.id },
              {
                onSuccess: () => toast.success('Venue released.'),
                onError: (error) => {
                  toastMutationError(error, onReload)
                },
              },
            )
          }}
        />
      ) : null}
    </div>
  )
}

function VenueSearch({ event }: { event: TabProps['event'] }) {
  const [page, setPage] = useState(1)
  const hold = useHoldVenue()
  const hasDates = Boolean(event.startsAt && event.endsAt)
  const search = useVenueSearch(
    hasDates
      ? {
          from: event.startsAt ?? '',
          to: event.endsAt ?? '',
          ...(event.expectedAttendance > 0 ? { minCapacity: event.expectedAttendance } : {}),
          page,
          pageSize: PAGE_SIZE,
        }
      : undefined,
  )

  if (!hasDates) {
    return (
      <EmptyState
        icon={CalendarX}
        title="Add dates first"
        description="Venues are searched for the event's start and end time."
        action={
          <Button asChild variant="outline" size="sm">
            <Link to={`/organizer/events/${event.id}`}>Edit details</Link>
          </Button>
        }
        className="rounded-xl border border-dashed"
      />
    )
  }

  return (
    <Section
      title="Available venues"
      description={`Free for the whole event${event.expectedAttendance > 0 ? ` and seating at least ${String(event.expectedAttendance)}` : ''}.`}
    >
      {search.isPending ? (
        <LoadingState label="Searching venues…" />
      ) : search.isError ? (
        <ErrorState error={search.error} onRetry={() => void search.refetch()} />
      ) : search.data.items.length === 0 ? (
        <EmptyState
          icon={Building2}
          title="No venue is free for this time"
          description="Try other dates or a smaller expected attendance."
          className="rounded-xl border border-dashed"
        />
      ) : (
        <>
          <ul className="grid gap-4 md:grid-cols-2">
            {search.data.items.map(({ venue, price }) => (
              <li key={venue.id} className="flex flex-col gap-3 rounded-xl border bg-card p-5">
                <div className="flex flex-col gap-1">
                  <span className="font-medium">{venue.name}</span>
                  <span className="inline-flex items-center gap-1 text-sm text-muted-foreground">
                    <MapPin className="size-3.5" aria-hidden="true" />
                    {venue.city}, {venue.country}
                  </span>
                  <span className="inline-flex items-center gap-1 text-sm text-muted-foreground">
                    <Users className="size-3.5" aria-hidden="true" />
                    Seats {venue.capacity}
                  </span>
                  {venue.featureCodes.length > 0 ? (
                    <span className="text-xs text-muted-foreground">{venue.featureCodes.join(' · ')}</span>
                  ) : null}
                </div>
                <div className="mt-auto flex items-center justify-between gap-2">
                  <span className="text-sm font-medium">{formatMoney(price.amount, price.currency)}</span>
                  <ConfirmDialog
                    trigger={
                      <Button size="sm" disabled={hold.isPending}>
                        Hold venue
                      </Button>
                    }
                    title={`Hold ${venue.name}?`}
                    description={`It is held for this event's time for ${formatMoney(price.amount, price.currency)}. The venue's manager confirms the hold.`}
                    confirmLabel="Hold venue"
                    onConfirm={() => {
                      hold.mutate(
                        { eventId: event.id, venueId: venue.id, from: event.startsAt ?? '', to: event.endsAt ?? '' },
                        {
                          onSuccess: () => toast.success(`${venue.name} is held for this event.`),
                          onError: (error) => {
                            toastMutationError(error)
                          },
                        },
                      )
                    }}
                  />
                </div>
              </li>
            ))}
          </ul>
          <Pager
            page={page}
            totalPages={search.data.totalPages}
            totalCount={search.data.totalCount}
            onPageChange={setPage}
            label="Venue pages"
          />
        </>
      )}
    </Section>
  )
}
