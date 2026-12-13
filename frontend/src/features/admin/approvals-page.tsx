import { useState } from 'react'
import { Link } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { Pager } from '@/components/pager'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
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
      <PageHeader title="Approval Center" description="Requests waiting for a decision." />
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
        <ul className="flex flex-col gap-3" aria-label="Approval requests">
          {approvals.data.items.map((request) => (
            <li key={request.id} className="rounded-xl border bg-card">
              <Link
                to={`/admin/approvals/${request.id}`}
                className="flex flex-col gap-2 rounded-xl p-4 hover:bg-muted/50 focus-visible:ring-[3px] focus-visible:ring-ring/50 focus-visible:outline-none sm:flex-row sm:items-center sm:justify-between"
              >
                <span className="min-w-0">
                  <span className="block font-medium break-words">{request.eventTitle}</span>
                  <span className="block text-sm text-muted-foreground">
                    {request.organizerName ?? 'Organizer'} ·{' '}
                    {request.eventStartsAt ? `${formatDateTime(request.eventStartsAt, 'UTC')} UTC` : 'No dates'} ·{' '}
                    {request.budgetPlanned && request.currency
                      ? formatMoney(request.budgetPlanned, request.currency)
                      : 'No budget'}
                  </span>
                </span>
                <span className="text-sm sm:text-right">
                  <span className="block font-medium">{statusLabel(request.status)}</span>
                  <span className="block text-muted-foreground">
                    {request.approvals} of {request.minApprovals} approvals · {roleLabel(request.requiredRole)} ·{' '}
                    {relativeTime(request.requestedAt)}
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
