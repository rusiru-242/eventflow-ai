import { Bot, Building2, CalendarX, ClipboardCheck, Package, Ticket, Wallet } from 'lucide-react'
import { Link } from 'react-router-dom'
import { AbstractArt } from '@/components/art'
import { ArrowUpRightIcon, EditorialHeading, SectionLabel } from '@/components/editorial'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { usePublicEvents } from '@/features/events/api'
import { seatsLabel } from '@/features/public/format'
import { formatMoney } from '@/lib/dates'
import { SITE_NAME, usePageMeta } from '@/lib/seo'
import { HERO_IMAGE } from '@/lib/site-config'
import { useAuthStore } from '@/stores/auth-store'

export const HOME_EVENT_COUNT = 6

const CAPABILITIES = [
  { icon: Ticket, title: 'Registration & tickets', text: 'Register, join waitlists and carry a QR ticket.' },
  { icon: Building2, title: 'Venues', text: 'Availability, holds and confirmed reservations without double booking.' },
  { icon: Package, title: 'Resources', text: 'Equipment stock, allocations and movements in one place.' },
  { icon: Wallet, title: 'Budgets', text: 'Budgets, expenses and rules checked before anything is approved.' },
  { icon: ClipboardCheck, title: 'Approvals', text: 'Clear approval steps with reminders and a full audit trail.' },
  {
    icon: Bot,
    title: 'AI-assisted planning',
    text: 'Agents draft plans and propose venues, equipment and budget fixes. They only propose: people approve every change.',
  },
] as const

const STEPS = [
  { tag: '01 / Plan', title: 'Brief & capacity', text: 'Set the dates, the expected crowd and a budget limit.' },
  {
    tag: '02 / AI suggestions',
    title: 'Venue & gear match',
    text: 'The AI proposes venues, equipment lists and budget fixes for you to review.',
  },
  {
    tag: '03 / Human approval',
    title: 'People decide',
    text: 'Nothing is booked or spent until a person accepts it, and approvers sign off by policy.',
  },
  {
    tag: '04 / Tickets',
    title: 'QR tickets',
    text: 'Attendees register online and keep a ticket with a QR code on their phone.',
  },
] as const

const FAQ = [
  {
    q: 'Does the AI book anything for me?',
    a: 'No. The AI only proposes a plan, a venue shortlist, an equipment list or a budget fix. Nothing is held, spent or changed until a person accepts it, and approvals follow your approval policy.',
  },
  {
    q: 'How do tickets work?',
    a: 'Every registration gets a ticket with a QR code, shown under My tickets in your account.',
  },
  {
    q: 'What happens when an event is full?',
    a: 'You can join the waitlist. Seats left are shown on every event.',
  },
] as const

const dayMonth = (iso: string, timeZone: string) => {
  try {
    return new Intl.DateTimeFormat('en-GB', { day: '2-digit', month: 'short', timeZone })
      .format(new Date(iso))
      .toUpperCase()
  } catch {
    return new Intl.DateTimeFormat('en-GB', { day: '2-digit', month: 'short', timeZone: 'UTC' })
      .format(new Date(iso))
      .toUpperCase()
  }
}

/** Public landing page: the hero, what works today, how AI and people share the work, the next public events and a short FAQ. */
export function HomePage() {
  usePageMeta({
    title: SITE_NAME,
    description:
      'Find upcoming events and register in seconds. EventFlow AI runs venues, resources, budgets and approvals.',
  })
  const status = useAuthStore((state) => state.status)
  const events = usePublicEvents({ page: 1, pageSize: HOME_EVENT_COUNT })

  return (
    <div className="flex flex-col">
      <section className="relative isolate overflow-hidden bg-ink text-ink-foreground">
        {HERO_IMAGE ? (
          <img
            src={HERO_IMAGE.src}
            width={HERO_IMAGE.width}
            height={HERO_IMAGE.height}
            alt={HERO_IMAGE.alt}
            fetchPriority="high"
            className="absolute inset-0 -z-10 size-full object-cover"
          />
        ) : (
          <AbstractArt variant="hero" className="absolute inset-0 -z-10" />
        )}
        <div className="mx-auto flex min-h-[28rem] max-w-(--container-content) flex-col justify-end gap-6 px-4 pt-20 pb-10 sm:px-6 sm:pb-14 lg:min-h-[34rem] lg:px-10">
          <SectionLabel tone="on-ink">AI-assisted event management</SectionLabel>
          <p className="max-w-xl text-lg text-ink-foreground/90">
            Find an event, register in seconds and keep your ticket on your phone. Organizers run venues, equipment,
            budgets and approvals in one place.
          </p>
          <h1 className="text-[clamp(2.75rem,13vw,9rem)] leading-[0.95] font-extrabold tracking-[-0.05em] [overflow-wrap:anywhere]">
            {SITE_NAME}
          </h1>
          <nav aria-label="Get started" className="flex flex-wrap gap-3">
            <Button asChild size="lg" className="group bg-aqua text-aqua-foreground hover:bg-aqua/90">
              <Link to="/events">
                Browse events
                <ArrowUpRightIcon />
              </Link>
            </Button>
            {status === 'authenticated' ? (
              <Button
                asChild
                size="lg"
                variant="outline"
                className="border-ink-foreground/40 bg-transparent text-ink-foreground hover:bg-ink-foreground/10 hover:text-ink-foreground"
              >
                <Link to="/portal">Open my portal</Link>
              </Button>
            ) : status === 'anonymous' ? (
              <Button
                asChild
                size="lg"
                variant="outline"
                className="border-ink-foreground/40 bg-transparent text-ink-foreground hover:bg-ink-foreground/10 hover:text-ink-foreground"
              >
                <Link to="/register">Create an account</Link>
              </Button>
            ) : null}
          </nav>
        </div>
      </section>

      <section aria-labelledby="capabilities" className="bg-background">
        <div className="mx-auto w-full max-w-(--container-content) px-4 py-16 sm:px-6 lg:px-10 lg:py-24">
          <div className="flex flex-col gap-4">
            <SectionLabel>What works today</SectionLabel>
            <EditorialHeading id="capabilities" as="h2" size="lg" accent="with confidence">
              Plan every event
            </EditorialHeading>
          </div>
          <ul className="mt-10 grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {CAPABILITIES.map(({ icon: Icon, title, text }) => (
              <li
                key={title}
                className="group flex flex-col gap-3 rounded-xl border bg-card p-6 transition-colors duration-[180ms] hover:border-primary/60"
              >
                <span className="flex size-10 items-center justify-center rounded-full bg-secondary text-secondary-foreground">
                  <Icon className="size-5" aria-hidden="true" />
                </span>
                <p className="text-lg font-bold tracking-[-0.02em]">{title}</p>
                <p className="text-sm text-muted-foreground">{text}</p>
              </li>
            ))}
          </ul>
        </div>
      </section>

      <section aria-labelledby="how" className="border-y bg-tint text-tint-foreground">
        <div className="mx-auto grid w-full max-w-(--container-content) gap-10 px-4 py-16 sm:px-6 lg:grid-cols-[1fr_1.4fr] lg:px-10 lg:py-24">
          <div className="flex flex-col gap-5">
            <SectionLabel>How it works</SectionLabel>
            <EditorialHeading id="how" as="h2" size="lg" accent="people approve" breakAccent>
              AI proposes,
            </EditorialHeading>
            <p className="max-w-md text-muted-foreground">
              Every venue shortlist, equipment list and budget fix stays a draft until your designated approvers sign
              off.
            </p>
            <AbstractArt variant="rings" className="mt-2 hidden aspect-square w-full max-w-xs rounded-2xl lg:block" />
          </div>
          <ol className="grid content-start gap-4 sm:grid-cols-2">
            {STEPS.map((step) => (
              <li key={step.tag} className="flex flex-col gap-2 rounded-xl border bg-card p-5 text-card-foreground">
                <SectionLabel tone="default" className="text-[0.6875rem]">
                  {step.tag}
                </SectionLabel>
                <p className="text-lg font-bold tracking-[-0.02em]">{step.title}</p>
                <p className="text-sm text-muted-foreground">{step.text}</p>
              </li>
            ))}
          </ol>
        </div>
      </section>

      <section aria-labelledby="upcoming" className="grid lg:grid-cols-[minmax(0,2fr)_minmax(0,3fr)]">
        <div className="flex flex-col items-start justify-between gap-8 bg-aqua px-4 py-14 text-aqua-foreground sm:px-6 lg:px-10 lg:py-20">
          <div className="flex flex-col gap-5">
            <SectionLabel tone="on-aqua">Upcoming events</SectionLabel>
            <EditorialHeading id="upcoming" as="h2" size="lg" accent="events">
              Upcoming
            </EditorialHeading>
            <p className="max-w-sm text-aqua-muted">Reserve a seat in seconds and keep your QR ticket on your phone.</p>
          </div>
          <Button asChild size="lg" className="group bg-ink text-ink-foreground hover:bg-ink/90">
            <Link to="/events">
              Browse all events
              <ArrowUpRightIcon />
            </Link>
          </Button>
        </div>
        <div className="bg-ink px-4 py-10 text-ink-foreground sm:px-6 lg:px-10 lg:py-16">
          {events.isPending ? (
            <div className="rounded-xl bg-background text-foreground">
              <LoadingState label="Loading upcoming events…" rows={3} />
            </div>
          ) : events.isError ? (
            <div className="rounded-xl bg-background text-foreground">
              <ErrorState error={events.error} onRetry={() => void events.refetch()} retrying={events.isFetching} />
            </div>
          ) : events.data.items.length === 0 ? (
            <div className="rounded-xl bg-background text-foreground">
              <EmptyState
                icon={CalendarX}
                title="No upcoming events yet"
                description="Published events appear here as soon as organizers open registration."
              />
            </div>
          ) : (
            <ul className="flex flex-col divide-y divide-ink-foreground/15">
              {events.data.items.map((event) => {
                const seats = seatsLabel(event.seatsRemaining)
                const price =
                  event.priceFrom && event.currency
                    ? Number(event.priceFrom) === 0
                      ? 'Free'
                      : `From ${formatMoney(event.priceFrom, event.currency)}`
                    : null
                return (
                  <li
                    key={event.id}
                    className="group relative grid grid-cols-[5.5rem_minmax(0,1fr)] items-baseline gap-x-4 py-5 sm:grid-cols-[6.5rem_minmax(0,1fr)_auto]"
                  >
                    <span className="text-2xl font-bold tracking-[-0.03em] text-ink-accent tabular-nums sm:text-3xl">
                      {dayMonth(event.startsAt, event.timeZone)}
                    </span>
                    <div className="flex min-w-0 flex-col gap-1">
                      <Link
                        to={`/events/${event.slug}`}
                        className="text-lg font-semibold tracking-[-0.02em] outline-none after:absolute after:inset-0 after:content-[''] focus-visible:underline"
                      >
                        {event.title}
                      </Link>
                      <p className="font-mono text-xs tracking-wide text-ink-muted uppercase">
                        {[event.category.name, event.venueCity, price, seats].filter(Boolean).join(' · ')}
                      </p>
                    </div>
                    <span className="col-start-2 mt-2 inline-flex items-center gap-1 text-sm font-medium whitespace-nowrap text-ink-accent sm:col-start-auto sm:mt-0">
                      Event details
                      <ArrowUpRightIcon />
                    </span>
                  </li>
                )
              })}
            </ul>
          )}
        </div>
      </section>

      <section aria-labelledby="faq" className="bg-aqua text-aqua-foreground">
        <div className="mx-auto grid w-full max-w-(--container-content) gap-10 px-4 py-16 sm:px-6 lg:grid-cols-[1fr_1.6fr] lg:px-10 lg:py-24">
          <div className="flex flex-col gap-5">
            <SectionLabel tone="on-aqua">FAQ</SectionLabel>
            <EditorialHeading id="faq" as="h2" size="lg" accent="before you book" breakAccent>
              Clear answers
            </EditorialHeading>
          </div>
          <div className="flex flex-col divide-y divide-aqua-foreground/25 border-y border-aqua-foreground/25">
            {FAQ.map((item) => (
              <details key={item.q} className="group py-5">
                <summary className="flex min-h-11 cursor-pointer list-none items-center justify-between gap-4 text-lg font-semibold tracking-[-0.02em] [&::-webkit-details-marker]:hidden">
                  {item.q}
                  <span aria-hidden="true" className="font-mono text-xl group-open:hidden">
                    +
                  </span>
                  <span aria-hidden="true" className="hidden font-mono text-xl group-open:inline">
                    ×
                  </span>
                </summary>
                <p className="mt-2 max-w-2xl text-aqua-muted">{item.a}</p>
              </details>
            ))}
          </div>
        </div>
      </section>
    </div>
  )
}
