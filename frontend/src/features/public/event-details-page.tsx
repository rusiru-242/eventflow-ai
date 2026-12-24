import { ArrowLeft, CalendarDays, MapPin } from 'lucide-react'
import { Link, useParams } from 'react-router-dom'
import { AbstractArt } from '@/components/art'
import { SectionLabel } from '@/components/editorial'
import { Skeleton } from '@/components/ui/skeleton'
import { EmptyState, ErrorState } from '@/components/states'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { usePublicEvent } from '@/features/events/api'
import { RegistrationPanel } from '@/features/registrations/registration-panel'
import { ApiError } from '@/lib/api-client'
import { eventWhen } from '@/lib/dates'
import { summarize, usePageMeta } from '@/lib/seo'

/** One published event by slug: details, both times, city, ticket types with LKR prices and registration. */
export function EventDetailsPage() {
  const { slug } = useParams<{ slug: string }>()
  const event = usePublicEvent(slug)
  const notFound = event.error instanceof ApiError && event.error.status === 404

  usePageMeta({
    title: event.data?.title ?? (notFound ? 'Event not found' : 'Event'),
    description: event.data
      ? summarize(event.data.description, `${event.data.title}: details and registration on EventFlow AI.`)
      : undefined,
    ogType: 'article',
  })

  return (
    <div className="mx-auto flex max-w-(--container-content) flex-col gap-6 px-4 py-10 sm:px-6 lg:px-10">
      <div>
        <Button asChild variant="ghost" size="sm" className="-ml-2">
          <Link to="/events">
            <ArrowLeft aria-hidden="true" />
            All events
          </Link>
        </Button>
      </div>
      {event.isPending ? (
        <EventDetailsSkeleton />
      ) : notFound ? (
        <EmptyState
          title="Event not found"
          description="It may have ended, been cancelled or never been published."
          action={
            <Button asChild variant="outline">
              <Link to="/events">Browse events</Link>
            </Button>
          }
          className="rounded-xl border border-dashed"
        />
      ) : event.isError ? (
        <ErrorState error={event.error} onRetry={() => void event.refetch()} retrying={event.isFetching} />
      ) : (
        <EventDetails event={event.data} />
      )}
    </div>
  )
}

/** Same block structure as the loaded page, so the footer does not jump when the event arrives. */
function EventDetailsSkeleton() {
  return (
    <div role="status" aria-live="polite" className="grid gap-8 lg:grid-cols-[1fr_380px]">
      <span className="sr-only">Loading event…</span>
      <Skeleton className="aspect-[21/6] min-h-28 w-full rounded-xl lg:col-span-2" />
      <div className="flex min-h-96 flex-col gap-4">
        <Skeleton className="h-6 w-24" />
        <Skeleton className="h-24 w-full" />
        <Skeleton className="h-24 w-full" />
        <Skeleton className="h-40 w-full" />
      </div>
      <Skeleton className="h-72 w-full rounded-xl" />
    </div>
  )
}

function EventDetails({ event }: { event: NonNullable<ReturnType<typeof usePublicEvent>['data']> }) {
  const when = eventWhen(event.startsAt, event.endsAt, event.timeZone)
  return (
    <article className="grid gap-8 lg:grid-cols-[1fr_380px]">
      <AbstractArt className="aspect-[21/6] min-h-28 w-full rounded-xl border lg:col-span-2" variant="wave" />
      <div className="flex flex-col gap-6">
        <div className="flex flex-col gap-3">
          <div>
            <Badge variant="secondary">{event.category.name}</Badge>
          </div>
          <h1 className="text-display-lg font-extrabold tracking-[-0.03em] text-balance [overflow-wrap:anywhere]">
            {event.title}
          </h1>
        </div>
        <dl className="grid gap-3 text-sm sm:grid-cols-2">
          <div className="flex gap-3 rounded-xl border bg-card p-4">
            <dt>
              <CalendarDays className="size-5 text-primary" aria-hidden="true" />
              <span className="sr-only">When</span>
            </dt>
            <dd className="flex flex-col gap-1">
              <span className="font-medium">{when.local}</span>
              <span className="text-xs text-muted-foreground">Local time at the event ({event.timeZone})</span>
              {when.viewer ? <span className="text-xs text-muted-foreground">Your time: {when.viewer}</span> : null}
            </dd>
          </div>
          <div className="flex gap-3 rounded-xl border bg-card p-4">
            <dt>
              <MapPin className="size-5 text-primary" aria-hidden="true" />
              <span className="sr-only">Where</span>
            </dt>
            <dd className="font-medium">{event.venueCity ?? 'Venue to be announced'}</dd>
          </div>
        </dl>
        <section aria-labelledby="about-event" className="flex flex-col gap-2">
          <SectionLabel tone="muted" as="p">
            Details
          </SectionLabel>
          <h2 id="about-event" className="text-xl font-bold tracking-[-0.02em]">
            About this event
          </h2>
          {event.description ? (
            <p className="whitespace-pre-line text-muted-foreground">{event.description}</p>
          ) : (
            <p className="text-muted-foreground">The organizer has not added a description yet.</p>
          )}
        </section>
      </div>
      <aside
        aria-labelledby="tickets-heading"
        className="flex h-fit flex-col gap-4 rounded-xl border bg-card p-5 lg:sticky lg:top-24"
      >
        <h2 id="tickets-heading" className="text-xl font-bold tracking-[-0.02em]">
          Tickets
        </h2>
        <RegistrationPanel event={event} />
      </aside>
    </article>
  )
}
