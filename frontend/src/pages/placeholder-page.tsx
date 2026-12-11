import type { PortalPage } from '@/app/navigation'
import type { PhaseNumber } from '@/app/phases'
import { ComingSoon } from '@/components/coming-soon'
import { PageHeader } from '@/components/page-header'

interface PlaceholderPageProps {
  title: string
  description?: string | undefined
  phase: PhaseNumber
  aiPhase?: PhaseNumber | undefined
}

/** A page whose content a later phase builds: the real header, and the phase that builds it. */
export function PlaceholderPage({ title, description, phase, aiPhase }: PlaceholderPageProps) {
  return (
    <>
      <PageHeader title={title} description={description} />
      <ComingSoon phase={phase} aiPhase={aiPhase} />
    </>
  )
}

export function PortalPlaceholderPage({ page }: { page: PortalPage }) {
  return <PlaceholderPage title={page.title} description={page.description} phase={page.phase} aiPhase={page.aiPhase} />
}

/** Public placeholder: same content inside the public page width. */
export function PublicPlaceholderPage(props: PlaceholderPageProps) {
  return (
    <div className="mx-auto flex max-w-(--container-content) flex-col gap-6 px-4 py-10 sm:px-6">
      <PlaceholderPage {...props} />
    </div>
  )
}
