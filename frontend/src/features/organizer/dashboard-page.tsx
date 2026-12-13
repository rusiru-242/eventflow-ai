import { AlertTriangle, CalendarDays, CalendarPlus, ClipboardList, Ticket, UserCheck } from 'lucide-react'
import { lazy, Suspense } from 'react'
import { Link } from 'react-router-dom'
import { Can } from '@/components/can'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { StatCard } from '@/components/stat-card'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { useOrganizerDashboard } from '@/features/organizer/api'
import type { PendingAction } from '@/lib/api/types'
import { eventWhen, relativeTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

// Recharts is large: it loads only when the dashboard has something to chart.
const EventsByStatusChart = lazy(() =>
  import('@/features/organizer/dashboard-charts').then((m) => ({ default: m.EventsByStatusChart })),
)
const RegistrationsChart = lazy(() =>
  import('@/features/organizer/dashboard-charts').then((m) => ({ default: m.RegistrationsChart })),
)

const ACTION_LABELS: Record<string, string> = {
  'hold-expiring': 'Hold expiring',
  'changes-requested': 'Changes requested',
  'awaiting-approval': 'Awaiting approval',
  'awaiting-confirmations': 'Awaiting confirmation',
  'ready-to-schedule': 'Ready to schedule',
  'ready-to-publish': 'Ready to publish',
}

/** The API's links are app-relative paths (`/organizer/events/…`); anything else is not followed. */
function safeLink(link: string): string | null {
  return link.startsWith('/') && !link.startsWith('//') ? link : null
}

function PendingActionItem({ action }: { action: PendingAction }) {
  const to = safeLink(action.link)
  return (
    <li className="flex flex-col gap-1 p-4 sm:flex-row sm:items-center sm:justify-between">
      <div className="flex min-w-0 flex-col gap-0.5">
        <span className="text-xs font-medium tracking-wide text-muted-foreground uppercase">
          {ACTION_LABELS[action.kind] ?? action.kind}
          {action.dueAt ? ` · ${relativeTime(action.dueAt)}` : ''}
        </span>
        <span className="font-medium">{action.eventTitle}</span>
        <span className="text-sm text-muted-foreground">{action.message}</span>
      </div>
      {to ? (
        <Button asChild variant="outline" size="sm" className="shrink-0">
          <Link to={to}>Open</Link>
        </Button>
      ) : null}
    </li>
  )
}

/** /organizer: event counts by status, what needs doing, upcoming events and their registrations. */
export function OrganizerDashboardPage() {
  usePageMeta({ title: 'Organizer dashboard' })
  const dashboard = useOrganizerDashboard()

  return (
    <>
      <PageHeader
        title="Organizer dashboard"
        description="Your events, what needs your attention and how registrations are going."
        actions={
          <Can permission="events.create">
            <Button asChild>
              <Link to="/organizer/events/new">
                <CalendarPlus aria-hidden="true" />
                New event
              </Link>
            </Button>
          </Can>
        }
      />
      {dashboard.isPending ? (
        <LoadingState label="Loading your dashboard…" rows={4} />
      ) : dashboard.isError ? (
        <ErrorState error={dashboard.error} onRetry={() => void dashboard.refetch()} retrying={dashboard.isFetching} />
      ) : dashboard.data.totalEvents === 0 ? (
        <EmptyState
          icon={CalendarDays}
          title="No events yet"
          description="Create your first event: give it a title and dates, then book a venue and plan the budget."
          action={
            <Can permission="events.create">
              <Button asChild>
                <Link to="/organizer/events/new">Create an event</Link>
              </Button>
            </Can>
          }
          className="rounded-xl border border-dashed"
        />
      ) : (
        <>
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <StatCard label="Events" value={dashboard.data.totalEvents} icon={CalendarDays} />
            <StatCard label="Needs attention" value={dashboard.data.pendingActions.length} icon={AlertTriangle} />
            <StatCard label="Registered (upcoming)" value={dashboard.data.registrations.registered} icon={Ticket} />
            <StatCard label="Checked in" value={dashboard.data.registrations.checkedIn} icon={UserCheck} />
          </div>

          <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
            <Section title="Needs your attention" description="Holds that expire soon and steps waiting for you.">
              {dashboard.data.pendingActions.length === 0 ? (
                <EmptyState
                  icon={ClipboardList}
                  title="Nothing waiting"
                  description="Every event is on track."
                  className="rounded-xl border border-dashed"
                />
              ) : (
                <ul className="flex flex-col divide-y rounded-xl border bg-card">
                  {dashboard.data.pendingActions.map((action) => (
                    <PendingActionItem key={`${action.kind}:${action.eventId}`} action={action} />
                  ))}
                </ul>
              )}
            </Section>

            <Section
              title="Upcoming events"
              actions={
                <Button asChild variant="ghost" size="sm">
                  <Link to="/organizer/events">All events</Link>
                </Button>
              }
            >
              {dashboard.data.upcoming.length === 0 ? (
                <EmptyState
                  icon={CalendarDays}
                  title="No upcoming events"
                  description="Events with dates in the future appear here."
                  className="rounded-xl border border-dashed"
                />
              ) : (
                <ul className="flex flex-col divide-y rounded-xl border bg-card">
                  {dashboard.data.upcoming.map((event) => (
                    <li
                      key={event.id}
                      className="flex flex-col gap-1 p-4 sm:flex-row sm:items-center sm:justify-between"
                    >
                      <div className="flex min-w-0 flex-col gap-0.5">
                        <Link to={`/organizer/events/${event.id}`} className="font-medium hover:underline">
                          {event.title}
                        </Link>
                        <span className="text-sm text-muted-foreground">
                          {event.startsAt
                            ? eventWhen(event.startsAt, event.endsAt, event.timeZone).local
                            : 'No dates yet'}
                        </span>
                      </div>
                      <StatusBadge domain="event" status={event.status} />
                    </li>
                  ))}
                </ul>
              )}
            </Section>

            <Section title="Events by status">
              <div className="rounded-xl border bg-card p-4">
                <Suspense fallback={<LoadingState label="Loading chart…" rows={2} />}>
                  <EventsByStatusChart data={dashboard.data.eventsByStatus} />
                </Suspense>
              </div>
            </Section>

            <Section title="Seats taken" description="Registrations against ticket capacity, for upcoming events.">
              {dashboard.data.registrations.byEvent.length === 0 ? (
                <EmptyState
                  icon={Ticket}
                  title="No registrations yet"
                  description="Published events with ticket types show their seats here."
                  className="rounded-xl border border-dashed"
                />
              ) : (
                <div className="rounded-xl border bg-card p-4">
                  <Suspense fallback={<LoadingState label="Loading chart…" rows={2} />}>
                    <RegistrationsChart events={dashboard.data.registrations.byEvent} />
                  </Suspense>
                </div>
              )}
            </Section>
          </div>
        </>
      )}
    </>
  )
}
