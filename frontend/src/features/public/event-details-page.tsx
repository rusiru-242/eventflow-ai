import { ArrowLeft, CalendarDays, MapPin } from 'lucide-react'
import { Link, useParams } from 'react-router-dom'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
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
    <div className="mx-auto flex max-w-(--container-content) flex-col gap-6 px-4 py-10 sm:px-6">
      <div>
        <Button asChild variant="ghost" size="sm" className="-ml-2">
          <Link to="/events">
            <ArrowLeft aria-hidden="true" />
            All events
          </Link>
        </Button>
      </div>
      {event.isPending ? (
        <LoadingState label="Loading event…" rows={5} />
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

function EventDetails({ event }: { event: NonNullable<ReturnType<typeof usePublicEvent>['data']> }) {
  const when = eventWhen(event.startsAt, event.endsAt, event.timeZone)
  return (
    <article className="grid gap-8 lg:grid-cols-[1fr_380px]">
      <div className="flex flex-col gap-5">
        <div className="flex flex-col gap-3">
          <div>
            <Badge variant="secondary">{event.category.name}</Badge>
          </div>
          <h1 className="text-3xl font-bold tracking-tight sm:text-4xl">{event.title}</h1>
        </div>
        <dl className="grid gap-3 text-sm sm:grid-cols-2">
          <div className="flex gap-3 rounded-lg border bg-card p-4">
            <dt>
              <CalendarDays className="size-5 text-muted-foreground" aria-hidden="true" />
              <span className="sr-only">When</span>
            </dt>
            <dd className="flex flex-col gap-1">
              <span className="font-medium">{when.local}</span>
              <span className="text-xs text-muted-foreground">Local time at the event ({event.timeZone})</span>
              {when.viewer ? <span className="text-xs text-muted-foreground">Your time: {when.viewer}</span> : null}
            </dd>
          </div>
          <div className="flex gap-3 rounded-lg border bg-card p-4">
            <dt>
              <MapPin className="size-5 text-muted-foreground" aria-hidden="true" />
              <span className="sr-only">Where</span>
            </dt>
            <dd className="font-medium">{event.venueCity ?? 'Venue to be announced'}</dd>
          </div>
        </dl>
        <section aria-labelledby="about-event" className="flex flex-col gap-2">
          <h2 id="about-event" className="text-lg font-semibold">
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
        className="flex h-fit flex-col gap-4 rounded-xl border bg-card p-5 shadow-card"
      >
        <h2 id="tickets-heading" className="text-lg font-semibold">
          Tickets
        </h2>
        <RegistrationPanel event={event} />
      </aside>
    </article>
  )
}
