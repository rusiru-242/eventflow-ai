import { Loader2, RotateCcw, Sparkles, XCircle } from 'lucide-react'
import { toast } from 'sonner'
import { Section } from '@/components/section'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { useAiRunAction } from '@/features/ai/api'
import { durationLabel, stepLabel, SUGGESTION_LABEL } from '@/features/ai/labels'
import { PlanSections, ReviewSection } from '@/features/ai/plan-view'
import { toastMutationError } from '@/features/organizer/feedback'
import type { AiRunDetail, ProposalV1 } from '@/lib/api/types'
import { formatDateTime, formatMoney } from '@/lib/dates'
import { statusLabel } from '@/lib/statuses'

/** Said wherever a proposal or a run appears: which model wrote it and what that means. */
export function DemoNotice({ model }: { model?: string | null }) {
  // The built-in model reports itself as "fake-…"; anything else is a real provider.
  const real = Boolean(model) && !model?.startsWith('fake')
  return (
    <div
      role="note"
      className="flex gap-3 rounded-xl border border-status-ai-foreground/20 bg-status-ai p-4 text-sm text-status-ai-foreground"
    >
      <Sparkles className="mt-0.5 size-5 shrink-0" aria-hidden="true" />
      <div className="flex flex-col gap-1">
        <p className="font-medium">
          {real ? 'Demo data only: non-production AI tier' : 'Demo output: the built-in Fake model'}
        </p>
        <p>
          {real
            ? 'A real model wrote this on a non-production tier. Do not put real personal data in an event. It is a suggestion: nothing is booked, and only an accepted budget outline changes your event.'
            : 'Runs use a built-in Fake model, so the text is placeholder wording. Nothing is booked or changed until you accept a suggestion.'}
        </p>
      </div>
    </div>
  )
}

/** A run's status, progress, steps, cancel and retry, and its proposal once there is one. */
export function RunView({
  detail,
  timeZone,
  canReview = false,
  showProposals = true,
}: {
  detail: AiRunDetail
  timeZone: string
  canReview?: boolean
  showProposals?: boolean
}) {
  const { run, steps, proposals } = detail
  const action = useAiRunAction()

  const act = async (kind: 'cancel' | 'retry') => {
    try {
      await action.mutateAsync({ id: run.id, action: kind })
      toast.success(kind === 'cancel' ? 'Run cancelled.' : 'Run queued again.')
    } catch (error) {
      toastMutationError(error)
    }
  }

  return (
    <div className="flex flex-col gap-6">
      <Section title="Planning run">
        <div className="flex flex-col gap-4 rounded-xl border bg-card p-5">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="flex flex-wrap items-center gap-2" aria-live="polite">
              <StatusBadge domain="aiWorkflow" status={run.status} />
              <span className="text-sm text-muted-foreground">
                {run.progressStep ? stepLabel(run.progressStep) : 'Waiting to start'} · {run.progressPercent}%
              </span>
            </div>
            <div className="flex gap-2">
              {detail.canCancel ? (
                <Button variant="outline" size="sm" disabled={action.isPending} onClick={() => void act('cancel')}>
                  <XCircle aria-hidden="true" />
                  Cancel run
                </Button>
              ) : null}
              {detail.canRetry ? (
                <Button size="sm" disabled={action.isPending} onClick={() => void act('retry')}>
                  {action.isPending ? (
                    <Loader2 className="animate-spin" aria-hidden="true" />
                  ) : (
                    <RotateCcw aria-hidden="true" />
                  )}
                  Retry
                </Button>
              ) : null}
            </div>
          </div>
          <progress
            className="h-2 w-full overflow-hidden rounded-full accent-primary"
            aria-label="Run progress"
            max={100}
            value={run.progressPercent}
          />
          {run.error ? (
            <p role="alert" className="text-sm text-destructive">
              {run.error}
            </p>
          ) : null}
          {steps.length > 0 ? (
            <ol className="flex flex-col gap-2 text-sm">
              {steps.map((step) => (
                <li key={step.id} className="flex flex-wrap items-center justify-between gap-2">
                  <span>
                    {stepLabel(step.stepKey)}
                    {step.startedAt && step.finishedAt ? (
                      <span className="ml-2 text-xs text-muted-foreground tabular-nums">
                        {durationLabel(Date.parse(step.finishedAt) - Date.parse(step.startedAt))}
                      </span>
                    ) : null}
                  </span>
                  <StatusBadge domain="aiStep" status={step.status} />
                </li>
              ))}
            </ol>
          ) : null}
          <p className="text-xs text-muted-foreground">
            Requested {formatDateTime(run.createdAt, timeZone)}
            {run.attemptCount > 1 ? ` · ${String(run.attemptCount)} attempts` : ''}
            {run.model ? ` · model ${run.model}` : ''}
            {run.tokensUsed > 0 ? ` · ${String(run.tokensUsed)} tokens` : ''}
            {run.durationMs != null ? ` · took ${durationLabel(run.durationMs)}` : ''}
          </p>
        </div>
      </Section>
      {showProposals
        ? proposals.map((proposal) => (
            <div key={proposal.id} className="flex flex-col gap-6">
              <ProposalView proposal={proposal} timeZone={timeZone} />
              <ReviewSection proposal={proposal} canReview={canReview} />
            </div>
          ))
        : null}
    </div>
  )
}

function Items({ title, empty, items }: { title: string; empty: string; items: string[] }) {
  return (
    <div className="flex flex-col gap-2">
      <h3 className="text-sm font-semibold">{title}</h3>
      {items.length === 0 ? (
        <p className="text-sm text-muted-foreground">{empty}</p>
      ) : (
        <ul className="flex list-disc flex-col gap-1 pl-5 text-sm">
          {items.map((item, index) => (
            <li key={`${String(index)}:${item}`}>{item}</li>
          ))}
        </ul>
      )}
    </div>
  )
}

/** The proposal's content. Reviewing it (accept or reject) is a separate section. */
export function ProposalView({ proposal, timeZone }: { proposal: ProposalV1; timeZone: string }) {
  const { costEstimate } = proposal
  return (
    <Section
      title={`Proposal, version ${String(proposal.version)}`}
      description={`${proposal.status === 'Approved' ? 'Accepted' : statusLabel(proposal.status)} · ${formatDateTime(proposal.createdAt, timeZone)}`}
    >
      <div className="flex flex-col gap-5 rounded-xl border bg-card p-5">
        {proposal.plan ? (
          <>
            <p className="text-xs font-medium text-muted-foreground">{SUGGESTION_LABEL}</p>
            <PlanSections plan={proposal.plan} />
          </>
        ) : null}
        <p className="text-sm">{proposal.requirements.summary}</p>
        <Items
          title="Venue options"
          empty="No free venue fits."
          items={proposal.venueOptions.map((option) =>
            [
              ...option.fitReasons,
              option.priceEstimate ? formatMoney(option.priceEstimate, option.currency) : null,
              ...option.conflicts,
            ]
              .filter(Boolean)
              .join(' · '),
          )}
        />
        <Items
          title="Estimated cost"
          empty="Nothing to estimate."
          items={[
            ...costEstimate.lines.map(
              (line) => `${line.description}: ${formatMoney(line.amount, costEstimate.currency)}`,
            ),
            ...(costEstimate.lines.length > 0
              ? [`Total: ${formatMoney(costEstimate.total, costEstimate.currency)}`]
              : []),
          ]}
        />
        <Items title="Risks" empty="None listed." items={proposal.risks.map((risk) => risk.message)} />
        <Items title="Compliance notes" empty="None." items={proposal.complianceFlags.map((flag) => flag.message)} />
        <Items
          title="Approvals it would need"
          empty="None listed."
          items={proposal.requiredApprovals.map((a) => `${a.role} (${String(a.minApprovals)}): ${a.reason}`)}
        />
      </div>
    </Section>
  )
}
