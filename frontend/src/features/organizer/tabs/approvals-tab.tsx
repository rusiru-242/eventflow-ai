import { ClipboardCheck } from 'lucide-react'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { useEventApprovals } from '@/features/organizer/api'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { formatDateTime } from '@/lib/dates'
import type { ApprovalDecisionType } from '@/lib/api/types'

const DECISION_LABELS: Record<ApprovalDecisionType, string> = {
  Approve: 'Approved',
  Reject: 'Rejected',
  RequestChanges: 'Changes requested',
}

export function ApprovalsTab({ event, readiness }: TabProps) {
  const approvals = useEventApprovals(event.id)
  const submit = readiness.actions.find((a) => a.action === 'submit')

  return (
    <div className="flex flex-col gap-8">
      {submit && !submit.allowed ? (
        <Section title="Before you can submit">
          <ul className="flex list-disc flex-col gap-1 rounded-xl border bg-card p-5 pl-9 text-sm">
            {submit.reasons.map((reason) => (
              <li key={reason}>{reason}</li>
            ))}
          </ul>
        </Section>
      ) : null}
      <Section
        title="Approval requests"
        description="Approvers are chosen by the matching approval policy. You never decide your own request."
      >
        {approvals.isPending ? (
          <LoadingState label="Loading approvals…" rows={2} />
        ) : approvals.isError ? (
          <ErrorState error={approvals.error} onRetry={() => void approvals.refetch()} />
        ) : approvals.data.length === 0 ? (
          <EmptyState
            icon={ClipboardCheck}
            title="Not submitted yet"
            description="When the checklist is complete, use Submit for approval at the top of the page."
            className="rounded-xl border border-dashed"
          />
        ) : (
          <ol className="flex flex-col gap-4">
            {approvals.data.map(({ request, decisions }) => (
              <li key={request.id} className="flex flex-col gap-3 rounded-xl border bg-card p-5">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <span className="flex flex-wrap items-center gap-2">
                    <StatusBadge domain="approval" status={request.status} />
                    <span className="font-medium">{request.policyName ?? 'Approval'}</span>
                  </span>
                  <span className="text-sm text-muted-foreground">
                    {request.approvals} of {request.minApprovals} approvals from {request.requiredRole}
                  </span>
                </div>
                <p className="text-xs text-muted-foreground">
                  Requested {formatDateTime(request.requestedAt, event.timeZone)}
                  {request.closedAt ? ` · closed ${formatDateTime(request.closedAt, event.timeZone)}` : ''}
                </p>
                {decisions.length > 0 ? (
                  <ul className="flex flex-col divide-y border-t">
                    {decisions.map((decision) => (
                      <li key={decision.id} className="flex flex-col gap-1 pt-3 text-sm [&:not(:first-child)]:pb-0">
                        <span className="font-medium">
                          {DECISION_LABELS[decision.decision]} by {decision.approverName ?? decision.roleName}
                          {decision.isOverride ? ' (override)' : ''}
                        </span>
                        {decision.comment ? (
                          <blockquote className="border-l-2 pl-3 text-muted-foreground">{decision.comment}</blockquote>
                        ) : null}
                        <span className="text-xs text-muted-foreground">
                          {formatDateTime(decision.decidedAt, event.timeZone)}
                        </span>
                      </li>
                    ))}
                  </ul>
                ) : null}
              </li>
            ))}
          </ol>
        )}
      </Section>
    </div>
  )
}
