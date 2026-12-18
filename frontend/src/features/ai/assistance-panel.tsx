import { Sparkles } from 'lucide-react'
import { Section } from '@/components/section'
import { ErrorState, LoadingState } from '@/components/states'
import { Badge } from '@/components/ui/badge'
import { useApprovalAssistance } from '@/features/ai/budget-api'
import { kindLabel } from '@/features/ai/labels'
import { formatDateTime } from '@/lib/dates'

/**
 * What AI took part in the event behind an approval request. It sits next to the backend's rule results and never
 * replaces them: the verdict is the rule results, and AI text only explains them.
 */
export function AiAssistancePanel({ approvalId }: { approvalId: string }) {
  const assistance = useApprovalAssistance(approvalId)
  return (
    <Section title="AI assistance" description="Which AI agents took part, and what people did with their output.">
      {assistance.isPending ? (
        <LoadingState label="Loading AI assistance…" rows={2} />
      ) : assistance.isError ? (
        <ErrorState error={assistance.error} onRetry={() => void assistance.refetch()} />
      ) : (
        <div className="flex flex-col gap-4 text-sm">
          <p role="note" className="flex items-start gap-2 rounded-xl border bg-card p-3">
            <Sparkles className="mt-0.5 size-4 shrink-0" aria-hidden="true" />
            <span>{assistance.data.statement}</span>
          </p>
          {!assistance.data.used ? (
            <p className="text-muted-foreground">No AI was used for this event. Everything was done by hand.</p>
          ) : (
            <>
              <ul className="divide-y rounded-xl border bg-card" aria-label="AI runs">
                {assistance.data.runs.map((run) => (
                  <li key={run.runId} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3">
                    <span className="font-medium">{kindLabel(run.kind)}</span>
                    <span className="flex items-center gap-2">
                      <Badge variant={run.ai ? 'secondary' : 'outline'}>
                        {run.ai ? 'AI-assisted' : 'No AI result'}
                      </Badge>
                      <span className="text-muted-foreground">
                        {run.status} · {formatDateTime(run.createdAt, 'UTC')} UTC
                      </span>
                    </span>
                  </li>
                ))}
              </ul>
              {assistance.data.humanActions.length > 0 ? (
                <ul className="divide-y rounded-xl border bg-card" aria-label="What the organizer did with AI output">
                  {assistance.data.humanActions.map((action) => (
                    <li key={`${action.action}-${action.at}`} className="px-4 py-3">
                      {action.description}{' '}
                      <span className="text-muted-foreground">{formatDateTime(action.at, 'UTC')} UTC</span>
                    </li>
                  ))}
                </ul>
              ) : null}
              {assistance.data.ruleExplanations.length > 0 ? (
                <ul className="flex flex-col gap-2" aria-label="AI explanations of the rules">
                  {assistance.data.ruleExplanations.map((e) => (
                    <li key={e.ruleCode} className="rounded-xl border bg-card p-3">
                      <Badge variant="secondary">AI explanation</Badge>{' '}
                      <span className="font-medium">{e.ruleCode}</span>
                      <p className="mt-1">{e.text}</p>
                    </li>
                  ))}
                </ul>
              ) : null}
            </>
          )}
        </div>
      )}
    </Section>
  )
}
