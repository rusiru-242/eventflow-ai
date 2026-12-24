import { CalendarDays, MapPin, Ticket } from 'lucide-react'
import { Link } from 'react-router-dom'
import { AbstractArt } from '@/components/art'
import { ArrowUpRightIcon } from '@/components/editorial'
import { Badge } from '@/components/ui/badge'
import { eventWhen, formatMoney } from '@/lib/dates'
import type { PublicEventSummary } from '@/lib/api/types'
import { seatsLabel } from '@/features/public/format'

/** One published event in a list: title, category, both times, city, the lowest price and seats left. */
export function EventCard({ event }: { event: PublicEventSummary }) {
  const when = eventWhen(event.startsAt, event.endsAt, event.timeZone)
  const seats = seatsLabel(event.seatsRemaining)
  const soldOut = event.seatsRemaining !== null && event.seatsRemaining !== undefined && event.seatsRemaining <= 0
  return (
    <article className="group relative flex h-full flex-col overflow-hidden rounded-xl border bg-card transition-colors duration-[180ms] focus-within:ring-[3px] focus-within:ring-ring/50 hover:border-primary/60">
      <div className="relative">
        <AbstractArt className="aspect-[16/7] w-full" variant={event.id.charCodeAt(0) % 2 ? 'rings' : 'wave'} />
        <Badge variant="outline" className="absolute top-3 left-3 border-transparent bg-background text-foreground">
          {event.category.name}
        </Badge>
        <span className="absolute top-3 right-3 flex size-9 items-center justify-center rounded-full bg-aqua text-aqua-foreground">
          <ArrowUpRightIcon />
        </span>
      </div>
      <div className="flex flex-1 flex-col gap-3 p-5">
        {seats ? (
          <div className="flex flex-wrap items-center gap-2">
            <Badge
              variant={soldOut ? 'outline' : 'secondary'}
              className={soldOut ? 'text-muted-foreground' : undefined}
            >
              {seats}
            </Badge>
          </div>
        ) : null}
        <h3 className="text-xl leading-snug font-bold tracking-[-0.025em]">
          <Link to={`/events/${event.slug}`} className="outline-none after:absolute after:inset-0 after:content-['']">
            {event.title}
          </Link>
        </h3>
        {event.description ? <p className="line-clamp-2 text-sm text-muted-foreground">{event.description}</p> : null}
        <dl className="mt-auto flex flex-col gap-1.5 text-sm">
          <div className="flex gap-2">
            <dt>
              <CalendarDays className="mt-0.5 size-4 text-muted-foreground" aria-hidden="true" />
              <span className="sr-only">When</span>
            </dt>
            <dd className="flex flex-col">
              <span>{when.local}</span>
              {when.viewer ? <span className="text-xs text-muted-foreground">Your time: {when.viewer}</span> : null}
            </dd>
          </div>
          {event.venueCity ? (
            <div className="flex gap-2">
              <dt>
                <MapPin className="mt-0.5 size-4 text-muted-foreground" aria-hidden="true" />
                <span className="sr-only">Where</span>
              </dt>
              <dd>{event.venueCity}</dd>
            </div>
          ) : null}
          {event.priceFrom && event.currency ? (
            <div className="flex gap-2">
              <dt>
                <Ticket className="mt-0.5 size-4 text-muted-foreground" aria-hidden="true" />
                <span className="sr-only">Price</span>
              </dt>
              <dd>{Number(event.priceFrom) === 0 ? 'Free' : `From ${formatMoney(event.priceFrom, event.currency)}`}</dd>
            </div>
          ) : null}
        </dl>
      </div>
    </article>
  )
}
