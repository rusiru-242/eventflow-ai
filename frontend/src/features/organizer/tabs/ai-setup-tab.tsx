import { CircleCheck, CircleDashed, CircleX, Loader2, Sparkles } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Section } from '@/components/section'
import { ErrorState, LoadingState } from '@/components/states'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { useAiWorkflow, useCancelWorkflow, useStartStages } from '@/features/ai/budget-api'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { toastMutationError } from '@/features/organizer/feedback'
import type { WorkflowStage, WorkflowStartResponse } from '@/lib/api/types'
import { formatDateTime } from '@/lib/dates'

const STATUS: Record<string, string> = {
  not_started: 'Not started',
  queued: 'Waiting to start',
  running: 'Running',
  ready: 'Ready to review',
  failed: 'Did not finish',
  rejected: 'Rejected by validation',
  cancelled: 'Cancelled',
}

const NEXT: Record<string, string> = {
  planning: 'Start by asking for a plan.',
  accept_plan: 'Review the AI plan and accept or reject it.',
  venue_and_equipment: 'Ask for a venue shortlist and an equipment list. They run side by side.',
  hold_bookings: 'Hold a venue and request the equipment yourself.',
  budget_check: 'Check the budget against the rules.',
}

function StageIcon({ status }: { status: string }) {
  if (status === 'ready') return <CircleCheck className="size-5 text-status-success-foreground" aria-hidden="true" />
  if (status === 'queued' || status === 'running') return <Loader2 className="size-5 animate-spin" aria-hidden="true" />
  if (status === 'failed' || status === 'rejected' || status === 'cancelled')
    return <CircleX className="size-5 text-status-warning-foreground" aria-hidden="true" />
  return <CircleDashed className="size-5 text-muted-foreground" aria-hidden="true" />
}

/** The guided "AI-assisted setup": the stages in order, what each did, the steps only you can take, and cancel. */
export function AiSetupTab({ event }: TabProps) {
  const workflow = useAiWorkflow(event.id)
  const start = useStartStages(event.id)
  const cancel = useCancelWorkflow(event.id)
  const [last, setLast] = useState<WorkflowStartResponse | null>(null)

  if (workflow.isPending) return <LoadingState label="Loading the AI setup…" />
  if (workflow.isError) return <ErrorState error={workflow.error} onRetry={() => void workflow.refetch()} />
  const data = workflow.data
  const stage = (kind: string) => data.stages.find((s) => s.kind === kind)
  const busy = (kind: string) => ['queued', 'running'].includes(stage(kind)?.status ?? '')

  const begin = async (kinds: string[]) => {
    try {
      setLast(await start.mutateAsync(kinds))
    } catch (error) {
      toastMutationError(error)
    }
  }

  return (
    <div className="flex flex-col gap-8">
      <Section
        title="AI-assisted setup"
        description="Every stage is optional and every step needs you: the AI proposes, the backend's rules decide, and nothing is booked or approved by AI."
        actions={
          data.hasActiveRuns ? (
            <ConfirmDialog
              trigger={
                <Button variant="outline" size="sm" disabled={cancel.isPending}>
                  Cancel all AI runs
                </Button>
              }
              title="Cancel every running AI stage?"
              description="Holds, equipment requests, accepted plans and budget lines stay exactly as they are. Only the AI runs stop."
              confirmLabel="Cancel AI runs"
              destructive
              onConfirm={() => {
                cancel.mutate()
              }}
            />
          ) : null
        }
      >
        {!data.aiEnabled ? (
          <p role="note" className="rounded-xl border bg-card p-3 text-sm text-muted-foreground">
            The AI service is not connected. You can still use every manual path, and the rule-based venue list,
            equipment list and budget check.
          </p>
        ) : null}
        {data.nextAction && NEXT[data.nextAction] ? (
          <p role="note" className="flex items-center gap-2 rounded-xl border bg-card p-3 text-sm">
            <Sparkles className="size-4 shrink-0" aria-hidden="true" />
            <span>
              <span className="font-medium">Suggested next step:</span> {NEXT[data.nextAction]}
            </span>
          </p>
        ) : null}
        <p className="text-sm text-muted-foreground" data-testid="ai-quota">
          AI runs for this event in the last {data.quota.windowHours} hours: {data.quota.used} of {data.quota.cap}.
          {data.quota.remaining === 0 ? ' AI quota reached, try later.' : ''}
        </p>
        <div className="flex flex-wrap gap-2">
          <Button asChild variant="outline" size="sm">
            <Link to={`/organizer/events/${event.id}/planning`}>1. Ask for a plan</Link>
          </Button>
          <Button
            size="sm"
            disabled={!data.aiEnabled || start.isPending || busy('venue_search') || busy('resource_search')}
            onClick={() => void begin(['venue_search', 'resource_search'])}
          >
            {start.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
            2. Find venue and equipment together
          </Button>
          <Button
            size="sm"
            variant="outline"
            disabled={!data.aiEnabled || start.isPending || busy('budget_check')}
            onClick={() => void begin(['budget_check'])}
          >
            3. Check the budget
          </Button>
        </div>
        {last && last.outcomes.some((o) => !o.started) ? (
          <ul
            role="alert"
            className="rounded-xl border border-status-warning-foreground/30 bg-status-warning p-3 text-sm text-status-warning-foreground"
          >
            {last.outcomes
              .filter((o) => !o.started)
              .map((o) => (
                <li key={o.kind}>
                  {stageTitle(data.stages, o.kind)} was not started:{' '}
                  {(o.message ?? 'it was refused').replace(/\.$/, '')}. The other stages are not affected.
                </li>
              ))}
          </ul>
        ) : null}
        {cancel.isSuccess ? (
          <p role="status" className="text-sm text-muted-foreground">
            {cancel.data.cancelled} AI run(s) cancelled. Nothing you held or changed was touched.
          </p>
        ) : null}
      </Section>

      <Section title="Stages" description="Where each AI run stands. Times are in the event's time zone.">
        <ol className="flex flex-col gap-3" aria-label="AI stages">
          {data.stages.map((s, index) => (
            <StageRow key={s.kind} stage={s} number={index + 1} timeZone={event.timeZone} />
          ))}
        </ol>
      </Section>

      <Section
        title="Your checkpoints"
        description="These steps stay with you. They are read from your real plan, bookings and budget."
      >
        <ul className="flex flex-col gap-2" aria-label="Checkpoints">
          {data.checkpoints.map((c) => (
            <li key={c.key} className="flex items-start gap-3 rounded-xl border bg-card p-3 text-sm">
              {c.done ? (
                <CircleCheck className="mt-0.5 size-4 text-status-success-foreground" aria-hidden="true" />
              ) : (
                <CircleDashed className="mt-0.5 size-4 text-muted-foreground" aria-hidden="true" />
              )}
              <span>
                <span className="font-medium">{c.title}</span> — {c.done ? 'done' : 'waiting for you'}.{' '}
                <span className="text-muted-foreground">{c.detail}</span>
              </span>
            </li>
          ))}
        </ul>
      </Section>
    </div>
  )
}

function stageTitle(stages: readonly WorkflowStage[], kind: string): string {
  return stages.find((s) => s.kind === kind)?.title ?? kind
}

function StageRow({ stage, number, timeZone }: { stage: WorkflowStage; number: number; timeZone: string }) {
  return (
    <li className="flex flex-col gap-1 rounded-xl border bg-card p-4">
      <div className="flex flex-wrap items-center gap-2">
        <StageIcon status={stage.status} />
        <span className="font-medium">
          {number}. {stage.title}
        </span>
        <Badge variant="outline">{STATUS[stage.status] ?? stage.status}</Badge>
        {stage.provenance ? (
          <Badge variant={stage.provenance === 'ai_assisted' ? 'secondary' : 'outline'}>
            {stage.provenance === 'ai_assisted' ? 'AI-assisted' : 'Rule-based'}
          </Badge>
        ) : null}
        {stage.status === 'running' ? <span className="text-xs text-muted-foreground">{stage.progress}%</span> : null}
      </div>
      <p className="text-sm text-muted-foreground">
        {stage.queuedAt ? `Asked ${formatDateTime(stage.queuedAt, timeZone)}` : 'Not asked yet'}
        {stage.finishedAt ? ` · finished ${formatDateTime(stage.finishedAt, timeZone)}` : ''}
        {stage.attempts > 1 ? ` · ${String(stage.attempts)} attempts` : ''}
      </p>
      {stage.message ? <p className="text-sm text-status-warning-foreground">{stage.message}</p> : null}
      {stage.status === 'failed' || stage.status === 'rejected' || stage.status === 'cancelled' ? (
        <p className="text-sm text-muted-foreground">The rule-based result is still available.</p>
      ) : null}
      <Link className="w-fit text-sm underline underline-offset-4" to={stage.link}>
        Open {stage.title.toLowerCase()}
      </Link>
    </li>
  )
}
