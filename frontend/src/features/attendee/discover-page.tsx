import { PageHeader } from '@/components/page-header'
import { EventsBrowser } from '@/features/public/events-browser'
import { usePageMeta } from '@/lib/seo'

/** /app/discover: the published events, with the same filters as the public list. */
export function DiscoverPage() {
  usePageMeta({ title: 'Discover events' })
  return (
    <>
      <PageHeader title="Discover events" description="Open an event to see its tickets and register." />
      <EventsBrowser />
    </>
  )
}
