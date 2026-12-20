import { AlertTriangle, ClipboardCheck, Clock, PackageX } from 'lucide-react'
import { Suspense, type ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { CountBarChart, EventsByStatusChart } from '@/components/charts/lazy'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { StatCard } from '@/components/stat-card'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { useOverview, useSystemHealth } from '@/features/admin/api'
import { roleLabel } from '@/features/admin/labels'
import { usePermission } from '@/features/auth/session'
import { relativeTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

function CardLink({ to, children }: { to: string; children: ReactNode }) {
  return (
    <Link to={to} className="rounded-xl focus-visible:ring-[3px] focus-visible:ring-ring/50 focus-visible:outline-none">
      {children}
    </Link>
  )
}

/** /admin: the figures the signed-in staff member may see (the API leaves out the rest) and the system's health. */
export function OverviewPage() {
  usePageMeta({ title: 'Overview' })
  const overview = useOverview()
  const canSeeHealth = usePermission(['settings.manage', 'ai.monitor'])

  if (overview.isPending) return <LoadingState label="Loading the overview…" rows={5} />
  if (overview.isError) {
    return (
      <>
        <PageHeader title="Overview" />
        <ErrorState error={overview.error} onRetry={() => void overview.refetch()} />
      </>
    )
  }

  const data = overview.data
  const holds = data.holdsExpiring
  const hasCards = data.pendingApprovals != null || holds != null || data.activeShortages != null

  return (
    <>
      <PageHeader title="Overview" description="What needs attention across the platform." />

      {data.outbox && data.outbox.deadLetter > 0 ? (
        <p
          role="alert"
          className="flex items-center gap-2 rounded-md border bg-status-warning px-3 py-2 text-sm text-status-warning-foreground"
        >
          <AlertTriangle className="size-4 shrink-0" aria-hidden="true" />
          {data.outbox.deadLetter} outbox message(s) could not be delivered (dead-lettered). Check the API logs.
        </p>
      ) : null}

      {hasCards ? (
        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          {data.pendingApprovals != null ? (
            <CardLink to="/admin/approvals">
              <StatCard label="Pending approvals" value={data.pendingApprovals} icon={ClipboardCheck} />
            </CardLink>
          ) : null}
          {holds?.venue != null ? (
            <CardLink to="/admin/venues/reservations">
              <StatCard label="Venue holds expiring soon" value={holds.venue} hint="Within 48 hours" icon={Clock} />
            </CardLink>
          ) : null}
          {holds?.equipment != null ? (
            <CardLink to="/admin/resources/allocations">
              <StatCard
                label="Equipment holds expiring soon"
                value={holds.equipment}
                hint="Within 48 hours"
                icon={Clock}
              />
            </CardLink>
          ) : null}
          {data.activeShortages != null ? (
            <CardLink to="/admin/resources/shortages">
              <StatCard label="Equipment shortages" value={data.activeShortages} hint="Coming up" icon={PackageX} />
            </CardLink>
          ) : null}
        </div>
      ) : null}

      <div className="grid gap-6 xl:grid-cols-2">
        {data.eventsByStatus ? (
          <Section title="Events by status">
            {data.eventsByStatus.some((s) => s.count > 0) ? (
              <Suspense fallback={<LoadingState label="Loading the chart…" />}>
                <EventsByStatusChart data={data.eventsByStatus.map((s) => ({ ...s, count: s.count }))} />
              </Suspense>
            ) : (
              <EmptyState title="No events yet" />
            )}
          </Section>
        ) : null}
        {data.usersByRole ? (
          <Section title="Users by role" description="A user with two roles counts in both.">
            <Suspense fallback={<LoadingState label="Loading the chart…" />}>
              <CountBarChart
                rows={data.usersByRole.map((r) => ({ name: roleLabel(r.role), count: r.count }))}
                caption="Users by role"
                head={['Role', 'Users']}
                unit="users"
              />
            </Suspense>
          </Section>
        ) : null}
      </div>

      {canSeeHealth ? <HealthPanel /> : null}

      {data.recentActivity ? (
        <Section
          title="Recent activity"
          actions={
            <Link to="/admin/audit-logs" className="text-sm font-medium hover:underline">
              All audit logs
            </Link>
          }
        >
          {data.recentActivity.length === 0 ? (
            <EmptyState title="No activity yet" />
          ) : (
            <ul className="divide-y rounded-xl border bg-card">
              {data.recentActivity.map((entry) => (
                <li key={entry.id} className="flex flex-col gap-1 px-4 py-3 text-sm sm:flex-row sm:justify-between">
                  <span className="break-words">
                    <span className="font-medium">{entry.action}</span> · {entry.actorName ?? entry.actorType}
                  </span>
                  <time className="text-muted-foreground" dateTime={entry.occurredAt}>
                    {relativeTime(entry.occurredAt)}
                  </time>
                </li>
              ))}
            </ul>
          )}
        </Section>
      ) : null}
    </>
  )
}

function HealthPanel() {
  const health = useSystemHealth(true)
  return (
    <Section title="System health">
      {health.isPending ? (
        <LoadingState label="Checking the system…" />
      ) : health.isError ? (
        <ErrorState error={health.error} onRetry={() => void health.refetch()} />
      ) : (
        <div className="flex flex-col gap-3">
          <p className="text-sm">
            Version {health.data.version} · Database {health.data.databaseHealthy ? 'healthy' : 'unreachable'} · Outbox:{' '}
            {health.data.outbox.pending} pending, {health.data.outbox.deadLetter} dead-lettered
          </p>
          <p className="text-sm">
            E-mail delivery: {health.data.email.status === 'Disabled' ? <strong>DISABLED</strong> : 'configured'} · sent{' '}
            {health.data.email.sent}, failed {health.data.email.failed}
            {health.data.email.dropped > 0 ? `, dropped ${String(health.data.email.dropped)}` : ''} since this instance
            started
            {health.data.email.status === 'Disabled'
              ? '. Registration and password reset are unavailable until a sender is configured (RESEND_API_KEY, EMAIL_FROM_ADDRESS).'
              : ''}
          </p>
          <div
            className="overflow-x-auto rounded-xl border bg-card"
            tabIndex={0}
            role="region"
            aria-label="Background jobs"
          >
            <Table aria-label="Background jobs">
              <TableHeader>
                <TableRow>
                  <TableHead>Job</TableHead>
                  <TableHead>Last outcome</TableHead>
                  <TableHead>Last run</TableHead>
                  <TableHead>Items</TableHead>
                  <TableHead>Every</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {health.data.jobs.map((job) => (
                  <TableRow key={job.name}>
                    <TableCell className="font-medium">{job.name}</TableCell>
                    <TableCell>{job.enabled ? (job.lastOutcome ?? 'Not run yet') : 'Disabled'}</TableCell>
                    <TableCell>{job.lastStartedAt ? relativeTime(job.lastStartedAt) : '—'}</TableCell>
                    <TableCell>{job.itemsProcessed ?? '—'}</TableCell>
                    <TableCell>{job.intervalSeconds} s</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </div>
          <p className="text-xs text-muted-foreground">{health.data.note}</p>
        </div>
      )}
    </Section>
  )
}
