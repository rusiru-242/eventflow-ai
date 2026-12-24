import { Bell, CalendarCheck, CalendarX, Hourglass, Ticket } from 'lucide-react'
import { Link } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { StatCard } from '@/components/stat-card'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { useDashboard } from '@/features/attendee/api'
import { useCurrentUser } from '@/features/auth/session'
import { NotificationItem } from '@/features/attendee/notification-item'
import { eventWhen } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

/** /app: the attendee's next events, ticket and waitlist counts and the latest notifications. */
export function DashboardPage() {
  usePageMeta({ title: 'Dashboard' })
  const me = useCurrentUser()
  const dashboard = useDashboard()

  return (
    <>
      <PageHeader
        label="Attendee"
        title={me.data ? `Welcome, ${me.data.firstName}` : 'Dashboard'}
        description="Your upcoming events, tickets and latest notifications."
        actions={
          <Button asChild>
            <Link to="/app/discover">Discover events</Link>
          </Button>
        }
      />
      {dashboard.isPending ? (
        <LoadingState label="Loading your dashboard…" rows={4} />
      ) : dashboard.isError ? (
        <ErrorState error={dashboard.error} onRetry={() => void dashboard.refetch()} retrying={dashboard.isFetching} />
      ) : (
        <>
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <StatCard
              label="Upcoming registrations"
              value={dashboard.data.upcomingRegistrations}
              icon={CalendarCheck}
            />
            <StatCard label="Valid tickets" value={dashboard.data.validTickets} icon={Ticket} />
            <StatCard label="On a waitlist" value={dashboard.data.waitlistEntries} icon={Hourglass} />
            <StatCard label="Unread notifications" value={dashboard.data.unreadNotifications} icon={Bell} />
          </div>
          <div className="grid gap-6 lg:grid-cols-2">
            <Section
              title="Next events"
              actions={
                <Button asChild variant="ghost" size="sm">
                  <Link to="/app/registrations">All registrations</Link>
                </Button>
              }
            >
              {dashboard.data.nextRegistrations.length === 0 ? (
                <EmptyState
                  icon={CalendarX}
                  title="No upcoming events"
                  description="Events you register for appear here."
                  action={
                    <Button asChild variant="outline" size="sm">
                      <Link to="/app/discover">Find an event</Link>
                    </Button>
                  }
                  className="rounded-xl border border-dashed"
                />
              ) : (
                <ul className="flex flex-col divide-y rounded-xl border bg-card">
                  {dashboard.data.nextRegistrations.map((registration) => {
                    const when = registration.event.startsAt
                      ? eventWhen(registration.event.startsAt, registration.event.endsAt, registration.event.timeZone)
                      : null
                    return (
                      <li
                        key={registration.id}
                        className="flex flex-col gap-1 p-4 sm:flex-row sm:items-center sm:justify-between"
                      >
                        <div className="flex flex-col gap-0.5">
                          <Link to={`/events/${registration.event.slug}`} className="font-medium hover:underline">
                            {registration.event.title}
                          </Link>
                          <span className="text-sm text-muted-foreground">
                            {when?.local ?? 'Date to be announced'} · {registration.ticketTypeName}
                          </span>
                        </div>
                        {registration.ticketId ? (
                          <Button asChild variant="outline" size="sm">
                            <Link to={`/app/tickets/${registration.ticketId}`}>Show ticket</Link>
                          </Button>
                        ) : null}
                      </li>
                    )
                  })}
                </ul>
              )}
            </Section>
            <Section
              title="Latest notifications"
              actions={
                <Button asChild variant="ghost" size="sm">
                  <Link to="/app/notifications">All notifications</Link>
                </Button>
              }
            >
              {dashboard.data.recentNotifications.length === 0 ? (
                <EmptyState
                  icon={Bell}
                  title="No notifications yet"
                  description="We tell you here when something changes about your events."
                  className="rounded-xl border border-dashed"
                />
              ) : (
                <ul className="flex flex-col divide-y rounded-xl border bg-card">
                  {dashboard.data.recentNotifications.map((notification) => (
                    <li key={notification.id}>
                      <NotificationItem notification={notification} compact />
                    </li>
                  ))}
                </ul>
              )}
            </Section>
          </div>
        </>
      )}
    </>
  )
}
