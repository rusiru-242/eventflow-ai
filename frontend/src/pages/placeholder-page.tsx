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
