import { CircleCheck, CircleX, Loader2, Sparkles, TriangleAlert, Wallet } from 'lucide-react'
import { toast } from 'sonner'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { isAiBusy, useApplyBudgetFix, useBudgetCheck, useQueueBudgetRun } from '@/features/ai/budget-api'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { toastMutationError } from '@/features/organizer/feedback'
import { ApiError } from '@/lib/api-client'
import type { BudgetCheck, BudgetFixView, BudgetRuleView } from '@/lib/api/types'
import { formatMoney } from '@/lib/dates'

export const RULE_BASED_LABEL = 'Rule-based'
export const AI_ASSISTED_LABEL = 'AI-assisted — review before acting'

const EDITABLE = new Set(['Draft', 'ChangesRequested'])

/** The reason the AI text is not shown, in the words the organizer needs. */
function aiNotice(check: BudgetCheck): { tone: 'info' | 'warning'; text: string } | null {
  const { state, message } = check.ai
  if (check.stale) {
    return {
      tone: 'warning',
      text: 'The budget changed after the AI advice was written, so the explanations below are the standard ones. Run the check with AI again.',
    }
  }
  switch (state) {
    case 'queued':
    case 'running':
      return {
        tone: 'info',
        text: 'The budget agent is working on it. The results below stay as they are until it finishes.',
      }
    case 'not_enabled':
      return { tone: 'info', text: 'The AI service is not connected, so these are the standard explanations.' }
    case 'rejected':
      return {
        tone: 'warning',
        text: `The AI advice was rejected by validation, so these are the standard explanations.${message ? ` ${message}` : ''}`,
      }
    case 'failed':
      return {
        tone: 'warning',
        text: `The AI run did not finish${message ? `: ${message}` : ''}. These are the standard explanations.`,
      }
    default:
      return null
  }
}

function QueueError({ error }: { error: unknown }) {
  let text = 'The AI run could not be started. The rule-based check is still available.'
  if (error instanceof ApiError) {
    if (error.is('no-candidates')) text = 'Every rule passes, so there is nothing for the AI to explain.'
    else if (error.is('ai-event-cap') || error.status === 429) text = 'AI quota reached, try later.'
    else if (error.status === 409) text = 'A budget check is already running, or the event can no longer be changed.'
    else if (error.status === 501) text = 'The AI service is not connected. The rule-based check is still available.'
  }
  return (
    <p role="alert" className="text-sm text-destructive">
      {text}
    </p>
  )
}

export function BudgetCheckTab({ event }: TabProps) {
  const check = useBudgetCheck(event.id, 'latest')
  const queue = useQueueBudgetRun(event.id)
  const editable = EDITABLE.has(event.status)

  if (check.isPending) return <LoadingState label="Checking the budget…" />
  if (check.isError) {
    if (check.error instanceof ApiError && check.error.status === 409) {
      return (
        <Section title="Budget check" description="The check runs your budget rules against the budget's lines.">
          <EmptyState
            icon={Wallet}
            title="Create a budget first"
            description="Add a budget with at least one line on the Budget tab, then come back."
            className="rounded-xl border border-dashed"
          />
        </Section>
      )
    }
    return <ErrorState error={check.error} onRetry={() => void check.refetch()} />
  }

  const data = check.data
  const aiAssisted = data.provenance === 'ai_assisted'
  const busy = isAiBusy(data.ai.state) || queue.isPending
  const failing = data.rules.filter((r) => !r.passed)
  const notice = aiNotice(data)

  return (
    <div className="flex flex-col gap-8">
      <Section
        title="Budget check"
        description="The platform's rules decide whether the budget complies. AI can only explain them and put the suggested fixes in order; nothing changes until you apply a fix."
        actions={
          editable ? (
            <Button
              variant="outline"
              size="sm"
              disabled={busy || failing.length === 0}
              onClick={() => {
                queue.mutate()
              }}
            >
              {busy ? <Loader2 className="animate-spin" aria-hidden="true" /> : <Sparkles aria-hidden="true" />}
              Improve with AI
            </Button>
          ) : null
        }
      >
        <div className="flex flex-wrap items-center gap-2">
          <Badge variant={aiAssisted ? 'secondary' : 'outline'}>
            {aiAssisted ? AI_ASSISTED_LABEL : RULE_BASED_LABEL}
          </Badge>
          <span className="text-sm text-muted-foreground">
            Planned {formatMoney(data.total, data.currency)} of {formatMoney(data.limit, data.currency)} ·{' '}
            {failing.length === 0 ? 'every rule passes' : `${String(failing.length)} rule(s) not met`}
          </span>
        </div>
        {queue.error ? <QueueError error={queue.error} /> : null}
        {notice ? (
          <p
            role="note"
            className={`rounded-xl border p-3 text-sm ${notice.tone === 'warning' ? 'border-status-warning-foreground/30 bg-status-warning text-status-warning-foreground' : 'bg-card text-muted-foreground'}`}
          >
            {notice.text}
          </p>
        ) : null}
        {!editable ? (
          <p role="note" className="rounded-xl border bg-card p-3 text-sm text-muted-foreground">
            The budget is frozen while the event is {event.status}, so fixes cannot be applied.
          </p>
        ) : null}
        <p className="text-xs text-muted-foreground">{data.authority}</p>
        <ul className="flex flex-col gap-3" aria-label="Budget rules">
          {data.rules.map((rule) => (
            <RuleCard key={rule.ruleCode} rule={rule} />
          ))}
        </ul>
      </Section>

      <Section
        title="Suggested fixes"
        description="Each fix was recomputed by the rule engine on a copy of your budget. Applying one changes the budget through the same checks as editing it yourself."
      >
        {data.fixes.length === 0 ? (
          <EmptyState
            icon={CircleCheck}
            title={failing.length === 0 ? 'Nothing to fix' : 'No suggested fix applies'}
            description={
              failing.length === 0
                ? 'Every rule passes.'
                : 'No automatic change fixes these rules. Edit the budget lines yourself.'
            }
            className="rounded-xl border border-dashed"
          />
        ) : (
          <ol className="flex flex-col gap-3" aria-label="Suggested fixes">
            {data.fixes.map((fix) => (
              <FixCard key={fix.fix.id} fix={fix} check={data} eventId={event.id} editable={editable} />
            ))}
          </ol>
        )}
        {data.risks.length > 0 ? (
          <ul className="list-disc pl-5 text-sm text-muted-foreground" aria-label="Risks">
            {data.risks.map((risk) => (
              <li key={risk}>{risk}</li>
            ))}
          </ul>
        ) : null}
        {data.note && aiAssisted ? <p className="text-sm text-muted-foreground">{data.note}</p> : null}
      </Section>

      <Section title="What approval will ask">
        <p className="text-sm text-muted-foreground">{data.approval.note}</p>
      </Section>
    </div>
  )
}

function RuleCard({ rule }: { rule: BudgetRuleView }) {
  const Icon = rule.passed ? CircleCheck : rule.severity === 'Blocking' ? CircleX : TriangleAlert
  return (
    <li className="flex flex-col gap-1 rounded-xl border bg-card p-4">
      <div className="flex flex-wrap items-center gap-2">
        <Icon
          className={`size-4 ${rule.passed ? 'text-status-success-foreground' : rule.severity === 'Blocking' ? 'text-destructive' : 'text-status-warning-foreground'}`}
          aria-hidden="true"
        />
        <span className="font-medium">{rule.ruleName}</span>
        <Badge variant="outline">
          {rule.passed ? 'Passes' : rule.severity === 'Blocking' ? 'Not met — blocks submission' : 'Not met — warning'}
        </Badge>
        {!rule.passed ? (
          <Badge variant={rule.explanationSource === 'ai' ? 'secondary' : 'outline'}>
            {rule.explanationSource === 'ai' ? 'AI explanation' : 'Standard explanation'}
          </Badge>
        ) : null}
      </div>
      <p className="text-sm">{rule.message}</p>
      {!rule.passed ? <p className="text-sm text-muted-foreground">{rule.explanation}</p> : null}
    </li>
  )
}

function FixCard({
  fix,
  check,
  eventId,
  editable,
}: {
  fix: BudgetFixView
  check: BudgetCheck
  eventId: string
  editable: boolean
}) {
  const apply = useApplyBudgetFix(eventId)
  const { effect } = fix.fix
  const fixesRules = effect.ruleChanges.filter((c) => !c.passedBefore && c.passedAfter)
  const breaksRules = effect.ruleChanges.filter((c) => c.passedBefore && !c.passedAfter)
  const nameOf = (code: string) => check.rules.find((r) => r.ruleCode === code)?.ruleName ?? code

  const run = async () => {
    try {
      await apply.mutateAsync({ fixId: fix.fix.id, fingerprint: check.fingerprint })
      toast.success('Fix applied', { description: fix.fix.title })
    } catch (error) {
      if (error instanceof ApiError && error.is('stale-fix')) {
        toast.error('The budget changed', {
          description: 'This fix no longer applies as shown. The check was refreshed.',
        })
      } else {
        toastMutationError(error)
      }
    }
  }

  return (
    <li className="flex flex-col gap-2 rounded-xl border bg-card p-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="flex flex-col gap-1">
          <p className="font-medium">
            {fix.rank}. {fix.fix.title}
          </p>
          <div className="flex flex-wrap items-center gap-2">
            {fix.recommended ? <Badge>Recommended</Badge> : null}
            <Badge variant={fix.recommendedBy === 'ai' ? 'secondary' : 'outline'}>
              {fix.recommendedBy === 'ai' ? 'Ordered by AI' : 'Ordered by rules'}
            </Badge>
          </div>
        </div>
        {editable ? (
          <ConfirmDialog
            trigger={
              <Button size="sm" disabled={apply.isPending}>
                {apply.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
                Apply fix
              </Button>
            }
            title="Apply this fix?"
            description={
              <>
                {fix.fix.title}. The total goes from {formatMoney(effect.totalBefore, check.currency)} to{' '}
                {formatMoney(effect.totalAfter, check.currency)}. You can edit the line again afterwards.
              </>
            }
            confirmLabel="Apply fix"
            onConfirm={() => void run()}
          />
        ) : null}
      </div>
      <p className="text-sm text-muted-foreground">
        Total {formatMoney(effect.totalBefore, check.currency)} → {formatMoney(effect.totalAfter, check.currency)} ·{' '}
        {String(effect.failingBefore)} → {String(effect.failingAfter)} rule(s) not met
      </p>
      {fixesRules.length > 0 ? (
        <p className="text-sm">Makes pass: {fixesRules.map((c) => nameOf(c.ruleCode)).join(', ')}</p>
      ) : null}
      {breaksRules.length > 0 ? (
        <p className="text-sm text-status-warning-foreground">
          Would stop passing: {breaksRules.map((c) => nameOf(c.ruleCode)).join(', ')}
        </p>
      ) : null}
      {fix.reason ? <p className="text-sm">{fix.reason}</p> : null}
      {fix.tradeOff ? <p className="text-sm text-muted-foreground">Trade-off: {fix.tradeOff}</p> : null}
    </li>
  )
}
