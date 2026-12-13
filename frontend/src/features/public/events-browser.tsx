import { CalendarX, Search, X } from 'lucide-react'
import { useId, type ComponentProps } from 'react'
import { useSearchParams } from 'react-router-dom'
import { Pager } from '@/components/pager'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { useEventCategories, usePublicEvents } from '@/features/events/api'
import { EventCard } from '@/features/public/event-card'
import { dateParamToUtc, formText, readFilters } from '@/features/public/format'
import type { PublicEventsParams } from '@/lib/api/query-keys'

export const EVENTS_PAGE_SIZE = 12

const selectClass =
  'h-9 w-full rounded-md border border-input bg-transparent px-3 text-sm shadow-xs outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50 dark:bg-input/30'

/** Search, category and dates (in the URL), then the matching published events as cards. */
export function EventsBrowser({ headingLevel = 2 }: { headingLevel?: 2 | 3 }) {
  const [searchParams, setSearchParams] = useSearchParams()
  const filters = readFilters(searchParams)
  const categories = useEventCategories()
  const id = useId()

  const query: PublicEventsParams = {
    page: filters.page,
    pageSize: EVENTS_PAGE_SIZE,
    ...(filters.q ? { q: filters.q } : {}),
    ...(filters.category ? { category: filters.category } : {}),
  }
  const from = dateParamToUtc(filters.from)
  const to = dateParamToUtc(filters.to, true)
  if (from) query.from = from
  if (to) query.to = to
  const events = usePublicEvents(query)

  const update = (changes: Partial<Record<'q' | 'category' | 'from' | 'to' | 'page', string>>) => {
    const next = new URLSearchParams(searchParams)
    for (const [key, value] of Object.entries(changes)) {
      if (value) next.set(key, value)
      else next.delete(key)
    }
    if (!('page' in changes)) next.delete('page')
    setSearchParams(next, { replace: false })
  }

  const onSubmit: ComponentProps<'form'>['onSubmit'] = (event) => {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    update({
      q: formText(form, 'q').trim(),
      category: formText(form, 'category'),
      from: formText(form, 'from'),
      to: formText(form, 'to'),
    })
  }

  const filtered = Boolean(filters.q || filters.category || filters.from || filters.to)
  const Heading = headingLevel === 2 ? 'h2' : 'h3'

  return (
    <div className="flex flex-col gap-6">
      <form
        role="search"
        aria-label="Find events"
        onSubmit={onSubmit}
        // Re-mount when the URL changes (back/forward) so the inputs show the current filters.
        key={searchParams.toString()}
        className="grid gap-3 rounded-xl border bg-card p-4 shadow-card sm:grid-cols-2 lg:grid-cols-[2fr_1fr_1fr_1fr_auto] lg:items-end"
      >
        <div className="flex flex-col gap-2 sm:col-span-2 lg:col-span-1">
          <Label htmlFor={`${id}-q`}>Search</Label>
          <Input id={`${id}-q`} name="q" type="search" defaultValue={filters.q} placeholder="Title or description" />
        </div>
        <div className="flex flex-col gap-2">
          <Label htmlFor={`${id}-category`}>Category</Label>
          <select id={`${id}-category`} name="category" defaultValue={filters.category} className={selectClass}>
            <option value="">All categories</option>
            {(categories.data ?? [])
              .filter((category) => category.isActive)
              .map((category) => (
                <option key={category.id} value={category.slug}>
                  {category.name}
                </option>
              ))}
          </select>
        </div>
        <div className="flex flex-col gap-2">
          <Label htmlFor={`${id}-from`}>From</Label>
          <Input id={`${id}-from`} name="from" type="date" defaultValue={filters.from} />
        </div>
        <div className="flex flex-col gap-2">
          <Label htmlFor={`${id}-to`}>To</Label>
          <Input id={`${id}-to`} name="to" type="date" defaultValue={filters.to} min={filters.from || undefined} />
        </div>
        <div className="flex gap-2 sm:col-span-2 lg:col-span-1">
          <Button type="submit" className="flex-1 lg:flex-none">
            <Search aria-hidden="true" />
            Search
          </Button>
          {filtered ? (
            <Button
              type="button"
              variant="ghost"
              onClick={() => {
                setSearchParams(new URLSearchParams())
              }}
            >
              <X aria-hidden="true" />
              Clear
            </Button>
          ) : null}
        </div>
      </form>

      <section aria-labelledby={`${id}-results`} className="flex flex-col gap-4">
        <Heading id={`${id}-results`} className="sr-only">
          Results
        </Heading>
        {events.isPending ? (
          <LoadingState label="Loading events…" rows={4} />
        ) : events.isError ? (
          <ErrorState error={events.error} onRetry={() => void events.refetch()} retrying={events.isFetching} />
        ) : events.data.items.length === 0 ? (
          <EmptyState
            icon={CalendarX}
            title={filtered ? 'No events match your search' : 'No upcoming events yet'}
            description={
              filtered
                ? 'Try other words, another category or wider dates.'
                : 'Published events appear here as soon as organizers open registration.'
            }
            className="rounded-xl border border-dashed"
          />
        ) : (
          <>
            <p className="text-sm text-muted-foreground" aria-live="polite">
              {events.data.totalCount} {events.data.totalCount === 1 ? 'event' : 'events'}
            </p>
            <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
              {events.data.items.map((event) => (
                <li key={event.id}>
                  <EventCard event={event} />
                </li>
              ))}
            </ul>
            <Pager
              page={events.data.page}
              totalPages={events.data.totalPages}
              totalCount={events.data.totalCount}
              onPageChange={(page) => {
                update({ page: String(page) })
                document.getElementById('main-content')?.focus()
              }}
              label="Event pages"
            />
          </>
        )}
      </section>
    </div>
  )
}
