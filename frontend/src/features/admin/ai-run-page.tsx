import { useParams } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { ErrorState, LoadingState } from '@/components/states'
import { Section } from '@/components/section'
import { StatusBadge } from '@/components/status-badge'
import { Link } from 'react-router-dom'
import { useAiRun, useAiRuns } from '@/features/ai/api'
import { kindLabel } from '@/features/ai/labels'
import { formatDateTime } from '@/lib/dates'
import { DemoNotice, RunView } from '@/features/ai/run-view'
import { usePageMeta } from '@/lib/seo'

/** /admin/ai-workflows/:id: one run with its progress, errors and proposal. */
export function AiRunPage() {
  usePageMeta({ title: 'AI run' })
  const { id } = useParams()
  const detail = useAiRun(id)

  if (detail.isPending) return <LoadingState label="Loading the run…" />
  if (detail.isError) return <ErrorState error={detail.error} onRetry={() => void detail.refetch()} />
  return (
    <>
      <PageHeader title={detail.data.run.eventTitle} description="AI planning run. Times are UTC." />
      <DemoNotice model={detail.data.run.model} />
      <RunView detail={detail.data} timeZone="UTC" />
      <EventWorkflow eventId={detail.data.run.eventId} currentId={detail.data.run.id} />
    </>
  )
}

/** The event's runs side by side, oldest first: the guided workflow as the admin monitor sees it. */
function EventWorkflow({ eventId, currentId }: { eventId: string; currentId: string }) {
  const runs = useAiRuns({ eventId, pageSize: 50 })
  const items = [...(runs.data?.items ?? [])].sort((a, b) => a.createdAt.localeCompare(b.createdAt))
  if (items.length < 2) return null
  return (
    <Section
      title="Workflow of this event"
      description="Every AI run of the event in the order it was asked. Times are UTC."
    >
      <ol className="divide-y rounded-xl border bg-card text-sm" aria-label="Workflow runs">
        {items.map((run) => (
          <li key={run.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3">
            <span className="font-medium">
              {run.id === currentId ? (
                `${kindLabel(run.kind)} (this run)`
              ) : (
                <Link className="underline underline-offset-4" to={`/admin/ai-workflows/${run.id}`}>
                  {kindLabel(run.kind)}
                </Link>
              )}
            </span>
            <span className="flex items-center gap-2 text-muted-foreground">
              <StatusBadge domain="aiWorkflow" status={run.status} />
              {formatDateTime(run.createdAt, 'UTC')} · {run.attemptCount} attempt(s)
              {run.error ? ` · ${run.error}` : ''}
            </span>
          </li>
        ))}
      </ol>
    </Section>
  )
}
