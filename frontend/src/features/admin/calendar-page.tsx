import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { BookingActions } from '@/features/admin/booking-actions'
import { BookingCalendar } from '@/features/admin/booking-calendar'
import { useNow } from '@/features/admin/use-now'
import {
  addDays,
  dayKey,
  holdCountdown,
  viewDays,
  type CalendarEntry,
  type CalendarView,
} from '@/features/admin/calendar-model'
import { SelectField } from '@/features/admin/ui'
import { VENUE_TABS } from '@/features/admin/section-links'
import { SectionTabs } from '@/features/admin/ui'
import { usePermission } from '@/features/auth/session'
import { runMutation } from '@/features/organizer/feedback'
import {
  useConfirmReservation,
  useExtendHold,
  useReleaseReservation,
  useReservations,
} from '@/features/reservations/api'
import { useVenueAvailability, useVenues } from '@/features/venues/api'
import type { ReservationCalendarItem, VenueSummary } from '@/lib/api/types'
import { formatDateTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

/** /admin/venues/reservations: one venue's week or month, and its bookings with the actions on them. */
export function ReservationCalendarPage() {
  usePageMeta({ title: 'Reservation calendar' })
  const manages = usePermission('venues.manage')
  const venues = useVenues({ pageSize: 100, sort: 'name', ...(manages ? { manageable: true } : {}) })
  const [params, setParams] = useSearchParams()
  const selected = venues.data?.items.find((v) => v.id === params.get('venue')) ?? venues.data?.items[0]

  return (
    <>
      <PageHeader title="Reservation calendar" description="Held, confirmed and blocked time of a venue." />
      <SectionTabs label="Venue screens" tabs={VENUE_TABS} />
      {venues.isPending ? (
        <LoadingState label="Loading venues…" />
      ) : venues.isError ? (
        <ErrorState error={venues.error} onRetry={() => void venues.refetch()} />
      ) : !selected ? (
        <EmptyState title="No venues" description="You manage no venues yet." />
      ) : (
        <>
          <SelectField
            label="Venue"
            className="max-w-sm"
            value={selected.id}
            onChange={(e) => {
              setParams({ venue: e.target.value }, { replace: true })
            }}
          >
            {venues.data.items.map((venue) => (
              <option key={venue.id} value={venue.id}>
                {venue.name} ({venue.city})
              </option>
            ))}
          </SelectField>
          <VenueCalendar key={selected.id} venue={selected} />
        </>
      )}
    </>
  )
}

function VenueCalendar({ venue }: { venue: VenueSummary }) {
  const canSee = usePermission('reservations.read_any')
  const [view, setView] = useState<CalendarView>('week')
  const [anchor, setAnchor] = useState(() => dayKey(Date.now(), venue.timeZone))
  const days = viewDays(view, anchor)
  // A day of margin on each side covers every time zone.
  const from = `${addDays(days[0] ?? anchor, -1)}T00:00:00Z`
  const to = `${addDays(days.at(-1) ?? anchor, 2)}T00:00:00Z`
  const reservations = useReservations({ venueId: venue.id, from, to, pageSize: 100 })
  const availability = useVenueAvailability(venue.id, from, to)

  const error = (canSee ? reservations.error : null) ?? availability.error
  if (error) {
    return (
      <ErrorState
        error={error}
        onRetry={() => {
          void reservations.refetch()
          void availability.refetch()
        }}
      />
    )
  }
  if (availability.isPending || reservations.isPending) return <LoadingState label="Loading the calendar…" rows={5} />

  const items = (reservations.data?.items ?? []).filter((r) => r.status === 'Held' || r.status === 'Confirmed')
  const entries: CalendarEntry[] = [
    ...items.map((r) => ({
      id: r.id,
      kind: r.status === 'Held' ? ('Held' as const) : ('Confirmed' as const),
      title: r.eventTitle,
      from: r.from,
      to: r.to,
      holdExpiresAt: r.holdExpiresAt,
    })),
    ...(availability.data?.busy ?? [])
      .filter((b) => b.kind === 'Blocked')
      .map((b, i) => ({
        id: `block-${String(i)}-${b.from}`,
        kind: 'Blocked' as const,
        title: 'reason' in b && typeof b.reason === 'string' ? b.reason : 'Blocked',
        from: b.from,
        to: b.to,
      })),
  ]

  return (
    <>
      <BookingCalendar
        view={view}
        anchor={anchor}
        entries={entries}
        timeZone={venue.timeZone}
        onChange={(nextView, nextAnchor) => {
          setView(nextView)
          setAnchor(nextAnchor)
        }}
      />
      <OtherHolds inView={items.map((r) => r.id)} />
      <Section title="Bookings in this view">
        {items.length === 0 ? <EmptyState title="No bookings" /> : <ReservationRows items={items} />}
      </Section>
    </>
  )
}

/** Holds of any managed venue that the chosen venue and period do not show: nothing waiting stays out of sight. */
function OtherHolds({ inView }: { inView: string[] }) {
  const holds = useReservations({ status: 'Held', pageSize: 100 })
  const others = (holds.data?.items ?? []).filter((r) => !inView.includes(r.id))
  if (others.length === 0) return null
  return (
    <Section title="Other holds waiting for confirmation" description="Outside this venue or period.">
      <ReservationRows items={others} showVenue />
    </Section>
  )
}

function ReservationRows({ items, showVenue = false }: { items: ReservationCalendarItem[]; showVenue?: boolean }) {
  const canConfirm = usePermission('reservations.confirm')
  const now = useNow()
  const venues = useVenues({ pageSize: 100, sort: 'name' })
  const confirm = useConfirmReservation()
  const release = useReleaseReservation()
  const extend = useExtendHold()
  const busy = confirm.isPending || release.isPending || extend.isPending

  return (
    <ul className="divide-y rounded-xl border bg-card">
      {items.map((r) => {
        const timeZone = venues.data?.items.find((v) => v.id === r.venueId)?.timeZone ?? 'UTC'
        return (
          <li key={r.id} className="flex flex-col gap-2 px-4 py-3 sm:flex-row sm:items-center sm:justify-between">
            <div className="text-sm">
              <p className="flex flex-wrap items-center gap-2">
                <Link to={`/admin/events/${r.eventId}`} className="font-medium hover:underline">
                  {r.eventTitle}
                </Link>
                <StatusBadge domain="booking" status={r.status} />
              </p>
              <p className="text-muted-foreground">
                {showVenue ? `${r.venueName} · ` : ''}
                {formatDateTime(r.from, timeZone)} – {formatDateTime(r.to, timeZone)} · {r.organizerName ?? 'Organizer'}{' '}
                · {r.currency} {r.price}
                {r.status === 'Held' && r.holdExpiresAt ? ` · ${holdCountdown(r.holdExpiresAt, now)}` : ''}
              </p>
            </div>
            <BookingActions
              status={r.status}
              name={r.eventTitle}
              holdExpiresAt={r.holdExpiresAt}
              timeZone={timeZone}
              canConfirm={canConfirm}
              busy={busy}
              onConfirm={() => void runMutation(confirm.mutateAsync({ id: r.id }), 'Reservation confirmed')}
              onExtend={(holdExpiresAt) =>
                void runMutation(extend.mutateAsync({ id: r.id, holdExpiresAt }), 'Hold extended')
              }
              onRelease={() => void runMutation(release.mutateAsync({ id: r.id }), 'Reservation released')}
            />
          </li>
        )
      })}
    </ul>
  )
}
