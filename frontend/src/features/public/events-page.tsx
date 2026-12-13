import { PageHeader } from '@/components/page-header'
import { EventsBrowser } from '@/features/public/events-browser'
import { usePageMeta } from '@/lib/seo'

/** Public list of published events (anonymous). */
export function EventsPage() {
  usePageMeta({
    title: 'Events',
    description: 'Browse upcoming events on EventFlow AI: search by name, category and date, and see seats left.',
  })
  return (
    <div className="mx-auto flex max-w-(--container-content) flex-col gap-6 px-4 py-10 sm:px-6">
      <PageHeader title="Events" description="Upcoming public events. Times are shown where each event happens." />
      <EventsBrowser />
    </div>
  )
}
