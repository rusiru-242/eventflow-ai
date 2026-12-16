import { CheckCircle2, Loader2, XCircle } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { TextareaField } from '@/components/form-field'
import { Section } from '@/components/section'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { useReviewProposal } from '@/features/ai/api'
import { SUGGESTION_LABEL } from '@/features/ai/labels'
import { toastMutationError } from '@/features/organizer/feedback'
import type { PlanningSection, ProposalV1, ProposalValidationResult } from '@/lib/api/types'
import { formatMoney } from '@/lib/dates'

/** What each rule checks, in words an organizer can read. The server's message says why it failed. */
const RULE_TITLES: Record<string, string> = {
  PLAN_PRESENT: 'The proposal has a plan',
  PLAN_SHAPE: 'The plan has the expected sections and sizes',
  TEXT_LIMITS: 'Texts are within their length limits',
  NO_LINKS: 'No links, e-mail addresses or markup',
  AGENDA_WITHIN_EVENT: 'The agenda fits inside the event',
  TASK_TIMING: 'Task timing and priorities make sense',
  QUANTITY_BOUNDS: 'Equipment quantities are sensible',
  CAPACITY_BOUNDS: 'The venue capacity fits the expected attendance',
  CURRENCY: 'The budget uses the platform currency',
  AMOUNTS: 'Amounts are valid money values',
  BUDGET_SUM: 'The budget lines add up to the total',
  BUDGET_LIMIT: 'The total is within your budget limit',
}

/** Sections that stay on the proposal because there is nowhere to apply them yet. */
const SECTION_TITLES: Record<string, string> = {
  agenda: 'Agenda',
  tasks: 'Tasks',
  venueCriteria: 'Venue criteria',
  equipmentNeeds: 'Equipment needs',
  budgetOutline: 'Budget outline',
  assumptions: 'Assumptions',
  plan: 'Plan',
}
const sectionTitle = (key: string) => SECTION_TITLES[key] ?? key

function minutes(total: number) {
  const hours = Math.floor(total / 60)
  const rest = total % 60
  return hours > 0 ? `${String(hours)} h${rest > 0 ? ` ${String(rest)} min` : ''}` : `${String(rest)} min`
}

function Block({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div className="flex flex-col gap-2">
      <h3 className="text-sm font-semibold">{title}</h3>
      {children}
    </div>
  )
}

function List({ items, empty }: { items: string[]; empty: string }) {
  return items.length === 0 ? (
    <p className="text-sm text-muted-foreground">{empty}</p>
  ) : (
    <ul className="flex list-disc flex-col gap-1 pl-5 text-sm">
      {items.map((item, index) => (
        <li key={`${String(index)}:${item}`}>{item}</li>
      ))}
    </ul>
  )
}

/** The planning sections of a proposal: outline, tasks, venue criteria, equipment, budget outline and assumptions. */
export function PlanSections({ plan }: { plan: PlanningSection }) {
  const { budgetOutline: budget, venueCriteria: venue } = plan
  return (
    <div className="flex flex-col gap-5">
      <Block title="Event outline">
        <List
          empty="No agenda."
          items={plan.agenda.map(
            (item) =>
              `${minutes(item.startOffsetMinutes)} in, ${minutes(item.durationMinutes)}: ${item.title}${
                item.description ? ` — ${item.description}` : ''
              }`,
          )}
        />
      </Block>
      <Block title="Tasks">
        <List
          empty="No tasks."
          items={plan.tasks.map(
            (task) => `${task.title} (${task.priority.toLowerCase()}, ${String(task.dueDaysBeforeEvent)} days before)`,
          )}
        />
      </Block>
      <Block title="Venue criteria">
        <List
          empty="None."
          items={[
            `Room for at least ${String(venue.minCapacity)} people`,
            ...(venue.requiredFeatures.length > 0 ? [`Needs: ${venue.requiredFeatures.join(', ')}`] : []),
            ...(venue.preferredFeatures.length > 0 ? [`Nice to have: ${venue.preferredFeatures.join(', ')}`] : []),
            ...(venue.notes ? [venue.notes] : []),
          ]}
        />
      </Block>
      <Block title="Equipment needs">
        <List
          empty="None."
          items={plan.equipmentNeeds.map(
            (need) => `${String(need.quantity)} × ${need.category}${need.notes ? ` — ${need.notes}` : ''}`,
          )}
        />
      </Block>
      <Block title="Budget outline">
        <List
          empty="No lines."
          items={[
            ...budget.lines.map(
              (line) => `${line.category}: ${line.description} — ${formatMoney(line.amount, budget.currency)}`,
            ),
            ...(budget.lines.length > 0 ? [`Total: ${formatMoney(budget.total, budget.currency)}`] : []),
          ]}
        />
      </Block>
      <Block title="Assumptions">
        <List empty="None." items={plan.assumptions} />
      </Block>
    </div>
  )
}

/** One line per rule the backend checked: pass or fail, with its reason. */
export function ValidationList({ results }: { results: ProposalValidationResult[] }) {
  return (
    <Block title="Checks run by the backend">
      <ul className="flex flex-col gap-2 text-sm">
        {results.map((result) => (
          <li key={result.ruleCode} className="flex items-start gap-2">
            {result.passed ? (
              <CheckCircle2 className="mt-0.5 size-4 shrink-0 text-status-success-foreground" aria-hidden="true" />
            ) : (
              <XCircle className="mt-0.5 size-4 shrink-0 text-destructive" aria-hidden="true" />
            )}
            <span>
              <span className="sr-only">{result.passed ? 'Passed: ' : 'Failed: '}</span>
              {RULE_TITLES[result.ruleCode] ?? result.ruleCode}
              {result.passed ? null : <span className="block text-muted-foreground">{result.message}</span>}
            </span>
          </li>
        ))}
      </ul>
    </Block>
  )
}

/** Accept or reject a validated proposal of the organizer's own event. Both ask first; neither books anything. */
export function ReviewActions({ proposal }: { proposal: ProposalV1 }) {
  const review = useReviewProposal()
  const [rejecting, setRejecting] = useState(false)
  const [reason, setReason] = useState('')
  const trimmed = reason.trim()

  const accept = async () => {
    try {
      const result = await review.mutateAsync({ id: proposal.id, action: 'accept' })
      toast.success(
        result.applied.length > 0
          ? `Accepted. Applied: ${result.applied.map(sectionTitle).join(', ').toLowerCase()}.`
          : 'Accepted. Nothing could be applied automatically; the plan stays here to read.',
      )
    } catch (error) {
      toastMutationError(error)
    }
  }
  const reject = async () => {
    try {
      await review.mutateAsync({ id: proposal.id, action: 'reject', reason: trimmed })
      toast.success('Proposal rejected.')
      setRejecting(false)
      setReason('')
    } catch (error) {
      toastMutationError(error)
    }
  }

  return (
    <div className="flex flex-wrap gap-2">
      <ConfirmDialog
        title="Accept this suggestion?"
        description="Only the budget outline can be applied, as lines on your event's budget. Everything else stays on the proposal. Your event keeps its status and nothing is booked or sent for approval."
        confirmLabel="Accept"
        onConfirm={() => void accept()}
        trigger={
          <Button size="sm" disabled={review.isPending}>
            {review.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
            Accept suggestion
          </Button>
        }
      />
      <Button
        size="sm"
        variant="outline"
        disabled={review.isPending}
        onClick={() => {
          setRejecting(true)
        }}
      >
        Reject
      </Button>
      <Dialog
        open={rejecting}
        onOpenChange={(open) => {
          setRejecting(open)
        }}
      >
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Reject this suggestion</DialogTitle>
            <DialogDescription>Nothing is changed. Your reason is kept in the audit log.</DialogDescription>
          </DialogHeader>
          <TextareaField
            id="reject-reason"
            label="Reason"
            maxLength={500}
            value={reason}
            onChange={(e) => {
              setReason(e.target.value)
            }}
          />
          <DialogFooter>
            <Button
              variant="outline"
              onClick={() => {
                setRejecting(false)
              }}
            >
              Cancel
            </Button>
            <Button
              variant="destructive"
              disabled={trimmed.length === 0 || review.isPending}
              onClick={() => void reject()}
            >
              Reject suggestion
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  )
}

/** The review section of a proposal: the label, the checks and, for the owner, the actions. */
export function ReviewSection({ proposal, canReview }: { proposal: ProposalV1; canReview: boolean }) {
  const validation = proposal.validation ?? []
  return (
    <Section title="Review" description={SUGGESTION_LABEL}>
      <div className="flex flex-col gap-4 rounded-xl border bg-card p-5">
        {validation.length > 0 ? <ValidationList results={validation} /> : null}
        {proposal.status === 'Invalid' ? (
          <p role="alert" className="text-sm text-destructive">
            This suggestion failed the checks above, so it cannot be accepted. Save the planning request again to ask
            for a new one.
          </p>
        ) : null}
        {proposal.status === 'Validated' && canReview ? <ReviewActions proposal={proposal} /> : null}
        {proposal.status === 'Approved' ? (
          <p className="text-sm text-muted-foreground">Accepted by the organizer. Event approval is a separate step.</p>
        ) : null}
        {proposal.status === 'Rejected' ? (
          <p className="text-sm text-muted-foreground">Rejected by the organizer.</p>
        ) : null}
      </div>
    </Section>
  )
}
