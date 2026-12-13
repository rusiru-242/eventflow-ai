import { ArrowRight, Bot, Building2, CalendarX, ClipboardCheck, Package, Sparkles, Ticket, Wallet } from 'lucide-react'
import { Link } from 'react-router-dom'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { usePublicEvents } from '@/features/events/api'
import { EventCard } from '@/features/public/event-card'
import { SITE_NAME, usePageMeta } from '@/lib/seo'
import { useAuthStore } from '@/stores/auth-store'

export const HOME_EVENT_COUNT = 6

const CAPABILITIES = [
  { icon: Ticket, title: 'Registration & tickets', text: 'Register, join waitlists and carry a QR ticket.' },
  { icon: Building2, title: 'Venues', text: 'Availability, holds and confirmed reservations without double booking.' },
  { icon: Package, title: 'Resources', text: 'Equipment stock, allocations and movements in one place.' },
  { icon: Wallet, title: 'Budgets', text: 'Budgets, expenses and rules checked before anything is approved.' },
  { icon: ClipboardCheck, title: 'Approvals', text: 'Clear approval steps with reminders and a full audit trail.' },
] as const

/** Public landing page: what the platform does today, the next public events, and an honest word on AI. */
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
      <section className="border-b bg-(image:--ai-gradient)">
        <div className="mx-auto flex max-w-(--container-content) flex-col items-start gap-6 px-4 py-16 sm:px-6 lg:py-24">
          <p className="rounded-full bg-background/70 px-3 py-1 text-xs font-medium text-accent-foreground">
            Event management, with AI on the way
          </p>
          <h1 className="text-display font-bold tracking-tight">{SITE_NAME}</h1>
          <p className="max-w-2xl text-lg text-muted-foreground">
            Find an event, register in seconds and keep your ticket on your phone. Organizers run venues, equipment,
            budgets and approvals in one place.
          </p>
          <nav aria-label="Get started" className="flex flex-wrap gap-3">
            <Button asChild size="lg">
              <Link to="/events">
                Browse events
                <ArrowRight aria-hidden="true" />
              </Link>
            </Button>
            {status === 'authenticated' ? (
              <Button asChild size="lg" variant="outline">
                <Link to="/portal">Open my portal</Link>
              </Button>
            ) : status === 'anonymous' ? (
              <Button asChild size="lg" variant="outline">
                <Link to="/register">Create an account</Link>
              </Button>
            ) : null}
          </nav>
        </div>
      </section>

      <section aria-labelledby="upcoming" className="mx-auto w-full max-w-(--container-content) px-4 py-14 sm:px-6">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <h2 id="upcoming" className="text-2xl font-semibold tracking-tight">
            Upcoming events
          </h2>
          <Button asChild variant="ghost">
            <Link to="/events">
              See all events
              <ArrowRight aria-hidden="true" />
            </Link>
          </Button>
        </div>
        <div className="mt-6">
          {events.isPending ? (
            <LoadingState label="Loading upcoming events…" rows={3} />
          ) : events.isError ? (
            <ErrorState error={events.error} onRetry={() => void events.refetch()} retrying={events.isFetching} />
          ) : events.data.items.length === 0 ? (
            <EmptyState
              icon={CalendarX}
              title="No upcoming events yet"
              description="Published events appear here as soon as organizers open registration."
              className="rounded-xl border border-dashed"
            />
          ) : (
            <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
              {events.data.items.map((event) => (
                <li key={event.id}>
                  <EventCard event={event} />
                </li>
              ))}
            </ul>
          )}
        </div>
      </section>

      <section aria-labelledby="capabilities" className="border-t bg-muted/30">
        <div className="mx-auto w-full max-w-(--container-content) px-4 py-14 sm:px-6">
          <h2 id="capabilities" className="text-2xl font-semibold tracking-tight">
            What works today
          </h2>
          <ul className="mt-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {CAPABILITIES.map(({ icon: Icon, title, text }) => (
              <li key={title} className="flex flex-col gap-2 rounded-xl border bg-card p-5 shadow-card">
                <Icon className="size-5 text-primary" aria-hidden="true" />
                <p className="font-medium">{title}</p>
                <p className="text-sm text-muted-foreground">{text}</p>
              </li>
            ))}
            <li className="flex flex-col gap-2 rounded-xl border border-dashed bg-card p-5">
              <span className="flex items-center gap-2">
                <Bot className="size-5 text-primary" aria-hidden="true" />
                <span className="inline-flex items-center gap-1 rounded-full bg-status-ai px-2 py-0.5 text-xs font-medium text-status-ai-foreground">
                  <Sparkles className="size-3" aria-hidden="true" />
                  Not yet available
                </span>
              </span>
              <p className="font-medium">AI planning agents</p>
              <p className="text-sm text-muted-foreground">
                Agents that draft plans and propose venues, resources and budgets arrive in Phases 13–17. They will only
                propose: people approve every change.
              </p>
            </li>
          </ul>
        </div>
      </section>
    </div>
  )
}
