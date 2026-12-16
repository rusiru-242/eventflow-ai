import { useParams } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { ErrorState, LoadingState } from '@/components/states'
import { useAiRun } from '@/features/ai/api'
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
    </>
  )
}
