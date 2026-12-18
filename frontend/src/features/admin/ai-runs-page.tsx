import { useState } from 'react'
import { Link } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { Pager } from '@/components/pager'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { PAGE_SIZE, SelectField } from '@/features/admin/ui'
import { useAiRuns, type RunKind } from '@/features/ai/api'
import { durationLabel, kindLabel, stepLabel } from '@/features/ai/labels'
import type { AiWorkflowStatus } from '@/lib/api/types'
import { formatDateTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'
import { statusLabel } from '@/lib/statuses'

const STATUSES = ['Queued', 'Running', 'AwaitingReview', 'Failed', 'Cancelled'] as const
const KINDS: readonly RunKind[] = ['planning', 'venue_search', 'resource_search', 'budget_check']
const ZONE = 'UTC'

/** /admin/ai-workflows: every AI run (planning, venue and equipment search), newest first. */
export function AiRunsPage() {
  usePageMeta({ title: 'AI workflows' })
  const [status, setStatus] = useState<AiWorkflowStatus | ''>('')
  const [kind, setKind] = useState<RunKind | ''>('')
  const [page, setPage] = useState(1)
  const runs = useAiRuns({ page, pageSize: PAGE_SIZE, ...(status ? { status } : {}), ...(kind ? { kind } : {}) })

  return (
    <>
      <PageHeader
        title="AI workflows"
        description="Planning, venue-search and equipment-search runs, newest first. Times are UTC."
      />
      <div className="flex flex-wrap gap-4">
        <SelectField
          label="Kind"
          className="w-60"
          value={kind}
          onChange={(e) => {
            setKind(e.target.value as RunKind | '')
            setPage(1)
          }}
        >
          <option value="">All</option>
          {KINDS.map((k) => (
            <option key={k} value={k}>
              {kindLabel(k)}
            </option>
          ))}
        </SelectField>
        <SelectField
          label="Status"
          className="w-60"
          value={status}
          onChange={(e) => {
            setStatus(e.target.value as AiWorkflowStatus | '')
            setPage(1)
          }}
        >
          <option value="">All</option>
          {STATUSES.map((s) => (
            <option key={s} value={s}>
              {statusLabel(s)}
            </option>
          ))}
        </SelectField>
      </div>
      {runs.isPending ? (
        <LoadingState label="Loading runs…" />
      ) : runs.isError ? (
        <ErrorState error={runs.error} onRetry={() => void runs.refetch()} />
      ) : runs.data.items.length === 0 ? (
        <EmptyState title="No runs match" />
      ) : (
        <>
          <ul className="flex flex-col divide-y rounded-xl border bg-card">
            {runs.data.items.map((run) => (
              <li key={run.id} className="flex flex-wrap items-center justify-between gap-3 p-4 text-sm">
                <div className="flex min-w-0 flex-col gap-1">
                  <Link
                    to={`/admin/ai-workflows/${run.id}`}
                    className="font-medium text-primary underline-offset-4 hover:underline"
                  >
                    {run.eventTitle}
                  </Link>
                  <span className="text-xs text-muted-foreground">
                    {kindLabel(run.kind)} · {formatDateTime(run.createdAt, ZONE)} ·{' '}
                    {run.isSample
                      ? 'Sample definition, never run'
                      : `${run.progressStep ? stepLabel(run.progressStep) : 'Not started'} · ${String(run.progressPercent)}%`}
                    {run.isSample ? null : ` · ${String(run.attemptCount)} attempt${run.attemptCount === 1 ? '' : 's'}`}
                    {run.tokensUsed > 0 ? ` · ${String(run.tokensUsed)} tokens` : ''}
                  </span>
                  {run.error ? <span className="text-xs text-destructive">{run.error}</span> : null}
                </div>
                <dl className="flex items-baseline gap-2 text-xs sm:ml-auto">
                  <dt className="text-muted-foreground">Latency</dt>
                  <dd className="min-w-14 text-right tabular-nums">
                    {run.durationMs == null ? '—' : durationLabel(run.durationMs)}
                  </dd>
                </dl>
                <StatusBadge domain="aiWorkflow" status={run.status} />
              </li>
            ))}
          </ul>
          <Pager
            page={page}
            totalPages={runs.data.totalPages}
            totalCount={runs.data.totalCount}
            onPageChange={setPage}
          />
        </>
      )}
    </>
  )
}
