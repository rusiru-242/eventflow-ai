import { Loader2 } from 'lucide-react'
import { useState } from 'react'
import { useParams } from 'react-router-dom'
import { toast } from 'sonner'
import { FormAlert, TextareaField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { AiAssistancePanel } from '@/features/ai/assistance-panel'
import { useApproval, useDecideApproval } from '@/features/approvals/api'
import { roleLabel } from '@/features/admin/labels'
import { Facts } from '@/features/admin/ui'
import { usePermission } from '@/features/auth/session'
import { useEventReadiness } from '@/features/organizer/api'
import type { ApprovalDecisionType, ApprovalDetail } from '@/lib/api/types'
import { readinessDetail } from '@/lib/readiness'
import { eventWhen, formatDateTime } from '@/lib/dates'
import { describeError } from '@/lib/errors'
import { usePageMeta } from '@/lib/seo'
import { statusLabel } from '@/lib/statuses'

const LIST = 'divide-y rounded-xl border bg-card text-sm'
const ROW = 'flex flex-col gap-1 px-4 py-3 sm:flex-row sm:items-center sm:justify-between'

/** /admin/approvals/:id: everything an approver needs to decide, and the decision itself. */
export function ApprovalPage() {
  const { id = '' } = useParams()
  const approval = useApproval(id)
  usePageMeta({ title: approval.data?.request.eventTitle ?? 'Approval request' })

  if (approval.isPending) return <LoadingState label="Loading the request…" rows={6} />
  if (approval.isError) {
    return (
      <>
        <PageHeader title="Approval request" />
        <ErrorState error={approval.error} onRetry={() => void approval.refetch()} />
      </>
    )
  }
  const detail = approval.data
  const { request, event } = detail

  return (
    <>
      <PageHeader
        title={request.eventTitle}
        description={
          <span className="flex flex-wrap items-center gap-2">
            <StatusBadge domain="event" status={event.status} />
            <span>Request {statusLabel(request.status).toLowerCase()}</span>
          </span>
        }
        actions={<Decide detail={detail} />}
      />
      <Quorum approvals={request.approvals} needed={request.minApprovals} role={request.requiredRole} />
      <Facts
        rows={[
          ['Organizer', event.organizerName ?? '—'],
          ['Category', event.categoryName],
          ['When', event.startsAt ? eventWhen(event.startsAt, event.endsAt, event.timeZone).local : 'No dates'],
          ['Expected attendance', event.expectedAttendance],
          ['Policy', request.policyName ?? '—'],
        ]}
      />
      <ReadinessSnapshot eventId={request.eventId} />
      <BudgetSummary detail={detail} />
      <AiAssistancePanel approvalId={request.id} />
      <Section title="Venue and equipment">
        {!detail.reservation && detail.allocations.length === 0 ? (
          <EmptyState title="Nothing booked" />
        ) : (
          <ul className={LIST}>
            {detail.reservation ? (
              <li className={ROW}>
                <span>
                  <span className="font-medium">{detail.reservation.venueName}</span> ·{' '}
                  {formatDateTime(detail.reservation.from, event.timeZone)}
                </span>
                <StatusBadge domain="booking" status={detail.reservation.status} />
              </li>
            ) : null}
            {detail.allocations.map((a) => (
              <li key={a.id} className={ROW}>
                <span>
                  <span className="font-medium">{a.equipmentName}</span> × {a.quantity}
                </span>
                <StatusBadge domain="booking" status={a.status} />
              </li>
            ))}
          </ul>
        )}
      </Section>
      <Section title="Decisions">
        {detail.decisions.length === 0 ? (
          <EmptyState title="No decisions yet" />
        ) : (
          <ul className={LIST}>
            {detail.decisions.map((d) => (
              <li key={d.id} className="px-4 py-3">
                <p>
                  <span className="font-medium">{statusLabel(d.decision)}</span> by {d.approverName ?? 'an approver'} (
                  {roleLabel(d.roleName)}){d.isOverride ? ' — override' : ''} ·{' '}
                  <span className="text-muted-foreground">{formatDateTime(d.decidedAt, 'UTC')} UTC</span>
                </p>
                {d.comment ? <p className="mt-1 break-words whitespace-pre-line">{d.comment}</p> : null}
              </li>
            ))}
          </ul>
        )}
      </Section>
    </>
  )
}

function Quorum({ approvals, needed, role }: { approvals: number; needed: number; role: string }) {
  return (
    <div className="flex flex-col gap-2 rounded-xl border bg-card p-4">
      <p className="text-sm font-medium">
        {approvals} of {needed} approvals from {roleLabel(role)}
      </p>
      <progress
        className="h-2 w-full"
        max={needed}
        value={Math.min(approvals, needed)}
        aria-label="Approvals received"
      />
    </div>
  )
}

function ReadinessSnapshot({ eventId }: { eventId: string }) {
  const readiness = useEventReadiness(eventId)
  return (
    <Section title="Readiness" description="As the event stands now.">
      {readiness.isPending ? (
        <LoadingState />
      ) : readiness.isError ? (
        <ErrorState error={readiness.error} onRetry={() => void readiness.refetch()} />
      ) : (
        <ul className={LIST}>
          {readiness.data.items.map((item) => (
            <li key={item.key} className={ROW}>
              <span>{item.label}</span>
              <span className="text-muted-foreground">
                {item.ok ? 'Done' : 'Not done'}
                {item.detail ? ` — ${readinessDetail(item, readiness.data.timeZone)}` : ''}
              </span>
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}

function BudgetSummary({ detail }: { detail: ApprovalDetail }) {
  const budget = detail.budget
  return (
    <Section title="Budget">
      {!budget ? (
        <EmptyState title="No budget" />
      ) : (
        <>
          <p className="text-sm">
            Planned{' '}
            <span className="font-medium">
              {budget.currency} {budget.planned}
            </span>{' '}
            of a {budget.currency} {budget.totalLimit} limit
          </p>
          <ul className={LIST}>
            {budget.items.map((item) => (
              <li key={item.id} className={ROW}>
                <span>
                  <span className="font-medium">{item.category}</span> · {item.description}
                </span>
                <span>
                  {budget.currency} {item.amount}
                </span>
              </li>
            ))}
          </ul>
          <ul className={LIST} aria-label="Budget rule results">
            {budget.evaluation.results.map((rule) => (
              <li key={rule.ruleCode} className={ROW}>
                <span>
                  {rule.ruleName} — {rule.message}
                </span>
                <span className="font-medium">{rule.passed ? 'Passed' : `Failed (${rule.severity})`}</span>
              </li>
            ))}
          </ul>
        </>
      )}
    </Section>
  )
}

const DECISIONS: { value: ApprovalDecisionType; label: string; title: string; text: string }[] = [
  { value: 'Approve', label: 'Approve', title: 'Approve this event?', text: 'A comment is optional.' },
  {
    value: 'RequestChanges',
    label: 'Request changes',
    title: 'Request changes?',
    text: 'The organizer can edit and submit again. Say what has to change.',
  },
  { value: 'Reject', label: 'Reject', title: 'Reject this event?', text: 'Say why. The organizer sees your comment.' },
]

function Decide({ detail }: { detail: ApprovalDetail }) {
  const canDecide = usePermission('approvals.decide_assigned')
  const canOverride = usePermission('approvals.override')
  const [open, setOpen] = useState<{ decision: ApprovalDecisionType; override: boolean } | null>(null)
  if (detail.request.status !== 'Pending' || (!canDecide && !canOverride)) return null

  return (
    <>
      {canDecide
        ? DECISIONS.map((d) => (
            <Button
              key={d.value}
              variant={d.value === 'Approve' ? 'default' : d.value === 'Reject' ? 'destructive' : 'outline'}
              onClick={() => {
                setOpen({ decision: d.value, override: false })
              }}
            >
              {d.label}
            </Button>
          ))
        : null}
      {canOverride ? (
        <Button
          variant="outline"
          onClick={() => {
            setOpen({ decision: 'Approve', override: true })
          }}
        >
          Override
        </Button>
      ) : null}
      {open ? (
        <DecisionDialog
          requestId={detail.request.id}
          initial={open.decision}
          override={open.override}
          onClose={() => {
            setOpen(null)
          }}
        />
      ) : null}
    </>
  )
}

export function DecisionDialog({
  requestId,
  initial,
  override,
  onClose,
}: {
  requestId: string
  initial: ApprovalDecisionType
  override: boolean
  onClose: () => void
}) {
  const decide = useDecideApproval()
  const [decision, setDecision] = useState(initial)
  const [comment, setComment] = useState('')
  const [error, setError] = useState<string>()
  const [failure, setFailure] = useState<string>()
  const info = DECISIONS.find((d) => d.value === decision) ?? DECISIONS[0]
  const needsComment = override || decision !== 'Approve'

  const submit = async () => {
    setFailure(undefined)
    if (needsComment && !comment.trim()) {
      setError(override ? 'An override needs a reason.' : 'A comment is required.')
      return
    }
    setError(undefined)
    try {
      await decide.mutateAsync({
        id: requestId,
        input: { decision, override, ...(comment.trim() ? { comment: comment.trim() } : {}) },
      })
      toast.success('Decision recorded')
      onClose()
    } catch (problem) {
      const { title, detail } = describeError(problem)
      setFailure(detail ?? title)
    }
  }

  return (
    <Dialog
      open
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
    >
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{override ? 'Override the approval process?' : info?.title}</DialogTitle>
          <DialogDescription>{override ? 'This decides the request on its own.' : info?.text}</DialogDescription>
        </DialogHeader>
        {override ? (
          <>
            <p className="rounded-md border bg-status-warning px-3 py-2 text-sm text-status-warning-foreground">
              An override skips the quorum and is recorded in the audit log with your name and reason.
            </p>
            <fieldset className="flex flex-wrap gap-4 text-sm">
              <legend className="mb-2 font-medium">Outcome</legend>
              {DECISIONS.map((d) => (
                <label key={d.value} className="flex items-center gap-2">
                  <input
                    type="radio"
                    name="override-decision"
                    checked={decision === d.value}
                    onChange={() => {
                      setDecision(d.value)
                    }}
                  />
                  {d.label}
                </label>
              ))}
            </fieldset>
          </>
        ) : null}
        <FormAlert message={failure} />
        <TextareaField
          id="decision-comment"
          label={override ? 'Reason' : needsComment ? 'Comment' : 'Comment (optional)'}
          value={comment}
          maxLength={2000}
          error={error}
          onChange={(e) => {
            setComment(e.target.value)
          }}
        />
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            Cancel
          </Button>
          <Button disabled={decide.isPending} onClick={() => void submit()}>
            {decide.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
            {override ? 'Override' : info?.label}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
