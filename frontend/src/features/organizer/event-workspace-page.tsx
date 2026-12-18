import { NavLink, useLocation, useParams } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { usePermissions } from '@/features/auth/session'
import { useEvent } from '@/features/events/api'
import { useEventReadiness, useReadinessFollowsMutations } from '@/features/organizer/api'
import { EventActions } from '@/features/organizer/event-actions'
import { AiSetupTab } from '@/features/organizer/tabs/ai-setup-tab'
import { ApprovalsTab } from '@/features/organizer/tabs/approvals-tab'
import { AttendeesTab } from '@/features/organizer/tabs/attendees-tab'
import { BudgetCheckTab } from '@/features/organizer/tabs/budget-check-tab'
import { BudgetTab } from '@/features/organizer/tabs/budget-tab'
import { FindEquipmentTab } from '@/features/organizer/tabs/find-equipment-tab'
import { FindVenueTab } from '@/features/organizer/tabs/find-venue-tab'
import { OverviewTab } from '@/features/organizer/tabs/overview-tab'
import { PlanningTab, ProposalTab } from '@/features/organizer/tabs/planning-tab'
import { ResourcesTab } from '@/features/organizer/tabs/resources-tab'
import { TicketsTab } from '@/features/organizer/tabs/tickets-tab'
import { VenueTab } from '@/features/organizer/tabs/venue-tab'
import { ApiError } from '@/lib/api-client'
import type { EventResponse, Readiness } from '@/lib/api/types'
import { eventWhen } from '@/lib/dates'
import { hasAnyPermission } from '@/lib/permissions'
import { usePageMeta } from '@/lib/seo'
import { cn } from '@/lib/utils'

export interface TabProps {
  event: EventResponse
  readiness: Readiness
  /** Refetches the event and its readiness (after a 412, for example). */
  onReload: () => void
}

/** The tabs, each a route under /organizer/events/:id (the readiness links point at them). */
const TABS = [
  { path: '', label: 'Overview', Component: OverviewTab },
  { path: 'tickets', label: 'Tickets', Component: TicketsTab },
  { path: 'venues', label: 'Venue', Component: VenueTab, permissions: ['venues.read'] },
  { path: 'resources', label: 'Resources', Component: ResourcesTab, permissions: ['equipment.read'] },
  { path: 'budget', label: 'Budget', Component: BudgetTab, permissions: ['budgets.manage_own', 'budgets.read_any'] },
  { path: 'approvals', label: 'Approvals', Component: ApprovalsTab },
  {
    path: 'attendees',
    label: 'Attendees',
    Component: AttendeesTab,
    permissions: ['attendees.read_own_events', 'attendees.read_any'],
  },
  { path: 'find-venue', label: 'Find venue', Component: FindVenueTab, permissions: ['planning.submit_own'] },
  {
    path: 'find-equipment',
    label: 'Find equipment',
    Component: FindEquipmentTab,
    permissions: ['planning.submit_own'],
  },
  {
    path: 'budget-check',
    label: 'Budget check',
    Component: BudgetCheckTab,
    permissions: ['budgets.manage_own', 'budgets.read_any'],
  },
  { path: 'ai-setup', label: 'AI setup', Component: AiSetupTab, permissions: ['planning.submit_own'] },
  { path: 'planning', label: 'AI planning', Component: PlanningTab, permissions: ['planning.submit_own'] },
  { path: 'proposal', label: 'AI proposal', Component: ProposalTab, permissions: ['proposals.read_own'], hidden: true },
] as const satisfies readonly {
  path: string
  label: string
  Component: (props: TabProps) => React.ReactNode
  permissions?: readonly string[]
  hidden?: boolean
}[]

/** /organizer/events/:id and its tabs: the event header with its next steps, then the active tab. */
export function EventWorkspacePage() {
  const { id } = useParams()
  const location = useLocation()
  const permissions = usePermissions()
  const event = useEvent(id)
  const readiness = useEventReadiness(id)
  useReadinessFollowsMutations(id)
  usePageMeta({ title: event.data?.title ?? 'Event' })

  const suffix = location.pathname.replace(/\/+$/, '').split('/').slice(4).join('/')
  const active = TABS.find((tab) => tab.path === suffix) ?? TABS[0]
  const base = `/organizer/events/${id ?? ''}`
  const reload = () => {
    void event.refetch()
    void readiness.refetch()
  }

  if (event.isPending || readiness.isPending) return <LoadingState label="Loading the event…" rows={5} />
  if (event.isError || readiness.isError) {
    const error = event.error ?? readiness.error
    const notFound = error instanceof ApiError && error.status === 404
    return (
      <>
        <PageHeader title={notFound ? 'Event not found' : 'Event'} />
        <ErrorState error={error} onRetry={notFound ? undefined : reload} retrying={event.isFetching} />
      </>
    )
  }

  const when = event.data.startsAt ? eventWhen(event.data.startsAt, event.data.endsAt, event.data.timeZone) : null
  const visible = TABS.filter(
    (tab) => !('hidden' in tab) && hasAnyPermission(permissions, 'permissions' in tab ? tab.permissions : undefined),
  )
  const { Component } = active

  return (
    <>
      <PageHeader
        title={event.data.title}
        description={
          <span className="flex flex-wrap items-center gap-2">
            <StatusBadge domain="event" status={event.data.status} />
            <span>{event.data.category.name}</span>
            <span aria-hidden="true">·</span>
            <span>{when ? when.local : 'No dates yet'}</span>
          </span>
        }
        actions={<EventActions event={event.data} readiness={readiness.data} onReload={reload} />}
      />
      <nav aria-label="Event sections" className="-mx-1 overflow-x-auto border-b">
        <ul className="flex min-w-max gap-1 px-1">
          {visible.map((tab) => (
            <li key={tab.path}>
              <NavLink
                to={tab.path ? `${base}/${tab.path}` : base}
                end
                className={({ isActive }) =>
                  cn(
                    '-mb-px inline-flex h-10 items-center border-b-2 px-3 text-sm font-medium whitespace-nowrap transition-colors',
                    isActive || (tab.path === 'planning' && active.path === 'proposal')
                      ? 'border-primary text-foreground'
                      : 'border-transparent text-muted-foreground hover:text-foreground',
                  )
                }
              >
                {tab.label}
              </NavLink>
            </li>
          ))}
        </ul>
      </nav>
      <div>
        <Component event={event.data} readiness={readiness.data} onReload={reload} />
      </div>
    </>
  )
}
