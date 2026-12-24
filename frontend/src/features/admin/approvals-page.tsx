import { useState } from 'react'
import { Link } from 'react-router-dom'
import { ArrowUpRightIcon } from '@/components/editorial'
import { PageHeader } from '@/components/page-header'
import { Pager } from '@/components/pager'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Badge } from '@/components/ui/badge'
import { useApprovals } from '@/features/approvals/api'
import { roleLabel } from '@/features/admin/labels'
import { PAGE_SIZE, SectionTabs, SelectField } from '@/features/admin/ui'
import { APPROVAL_TABS } from '@/features/admin/section-links'
import { usePermission } from '@/features/auth/session'
import type { ApprovalRequestStatus } from '@/lib/api/types'
import { formatDateTime, formatMoney, relativeTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'
import { statusLabel } from '@/lib/statuses'

/** /admin/approvals: the requests waiting for the caller's roles (never their own events). */
export function ApprovalsPage() {
  usePageMeta({ title: 'Approval Center' })
  const canDecide = usePermission(['approvals.decide_assigned', 'approvals.override'])
  return (
    <>
      <PageHeader
        label="Governance · AI proposes, people approve"
        title="Approval Center"
        description="Requests waiting for a decision."
      />
      <SectionTabs label="Approval screens" tabs={APPROVAL_TABS} />
      {canDecide ? <Inbox /> : <EmptyState title="Open Policies to manage approval routing" />}
    </>
  )
}

function Inbox() {
  const canOverride = usePermission('approvals.override')
  const [status, setStatus] = useState<ApprovalRequestStatus | ''>('Pending')
  const [all, setAll] = useState(false)
  const [page, setPage] = useState(1)
  const approvals = useApprovals({
    page,
    pageSize: PAGE_SIZE,
    ...(status ? { status } : {}),
    ...(all ? { mine: false } : {}),
  })

  return (
    <>
      <div className="flex flex-wrap items-end gap-3">
        <SelectField
          label="Status"
          value={status}
          onChange={(e) => {
            setStatus(e.target.value as ApprovalRequestStatus | '')
            setPage(1)
          }}
        >
          <option value="">All</option>
          {(['Pending', 'Approved', 'Rejected', 'ChangesRequested', 'Cancelled'] as const).map((s) => (
            <option key={s} value={s}>
              {statusLabel(s)}
            </option>
          ))}
        </SelectField>
        {canOverride ? (
          <SelectField
            label="Requests"
            value={all ? 'all' : 'mine'}
            onChange={(e) => {
              setAll(e.target.value === 'all')
              setPage(1)
            }}
          >
            <option value="mine">Assigned to my roles</option>
            <option value="all">All requests</option>
          </SelectField>
        ) : null}
      </div>
      {approvals.isPending ? (
        <LoadingState label="Loading approval requests…" />
      ) : approvals.isError ? (
        <ErrorState error={approvals.error} onRetry={() => void approvals.refetch()} />
      ) : approvals.data.items.length === 0 ? (
        <EmptyState title="Nothing to decide" description="New requests appear here as organizers submit events." />
      ) : (
        <ul className="flex flex-col gap-4" aria-label="Approval requests">
          {approvals.data.items.map((request) => (
            <li key={request.id} className="group rounded-xl border bg-card transition-colors hover:border-primary/60">
              <Link
                to={`/admin/approvals/${request.id}`}
                className="grid gap-4 rounded-xl p-5 focus-visible:ring-[3px] focus-visible:ring-ring/50 focus-visible:outline-none sm:grid-cols-[minmax(0,1fr)_auto]"
              >
                <span className="flex min-w-0 flex-col gap-2">
                  <span className="flex flex-wrap items-center gap-2">
                    <Badge variant="secondary">{statusLabel(request.status)}</Badge>
                    <Badge variant="outline">
                      {request.approvals} of {request.minApprovals} signed
                    </Badge>
                  </span>
                  <span className="text-xl font-bold tracking-[-0.025em] break-words">{request.eventTitle}</span>
                  <span className="text-sm text-muted-foreground">
                    {request.organizerName ?? 'Organizer'} ·{' '}
                    {request.eventStartsAt ? `${formatDateTime(request.eventStartsAt, 'UTC')} UTC` : 'No dates'}
                  </span>
                </span>
                <span className="flex flex-col gap-1 sm:items-end sm:text-right">
                  <span className="font-mono text-xs tracking-[0.12em] text-muted-foreground uppercase">
                    Planned budget
                  </span>
                  <span className="text-2xl font-bold tracking-[-0.03em] tabular-nums">
                    {request.budgetPlanned && request.currency
                      ? formatMoney(request.budgetPlanned, request.currency)
                      : 'No budget'}
                  </span>
                </span>
                <span className="flex items-center justify-between gap-3 border-t pt-3 font-mono text-xs tracking-wide text-muted-foreground uppercase sm:col-span-2">
                  <span>
                    {roleLabel(request.requiredRole)} · {relativeTime(request.requestedAt)}
                  </span>
                  <span className="inline-flex items-center gap-1 text-primary">
                    Review
                    <ArrowUpRightIcon />
                  </span>
                </span>
              </Link>
            </li>
          ))}
        </ul>
      )}
      {approvals.data ? (
        <Pager
          page={page}
          totalPages={approvals.data.totalPages}
          totalCount={approvals.data.totalCount}
          onPageChange={setPage}
        />
      ) : null}
    </>
  )
}
