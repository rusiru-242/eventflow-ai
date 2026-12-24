import { EditorialHeading, SectionLabel } from '@/components/editorial'
import { EventsBrowser } from '@/features/public/events-browser'
import { usePageMeta } from '@/lib/seo'

/** Public list of published events (anonymous). */
export function EventsPage() {
  usePageMeta({
    title: 'Events',
    description: 'Browse upcoming events on EventFlow AI: search by name, category and date, and see seats left.',
  })
  return (
    <div className="mx-auto flex max-w-(--container-content) flex-col gap-8 px-4 py-10 sm:px-6 lg:px-10 lg:py-14">
      <header className="flex flex-col gap-4 border-b pb-8">
        <SectionLabel>Upcoming events</SectionLabel>
        <EditorialHeading as="h1" size="lg" accent="worth attending">
          Discover gatherings
        </EditorialHeading>
        <p className="max-w-2xl text-muted-foreground">
          Upcoming public events. Times are shown where each event happens.
        </p>
      </header>
      <EventsBrowser />
    </div>
  )
}
