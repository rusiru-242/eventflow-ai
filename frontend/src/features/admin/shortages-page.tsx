import { useState } from 'react'
import { Link } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { addDays } from '@/features/admin/calendar-model'
import { SectionTabs } from '@/features/admin/ui'
import { RESOURCE_TABS } from '@/features/admin/section-links'
import { useShortages } from '@/features/resources/api'
import { formatDateTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

/** /admin/resources/shortages: where bookings need more than there is (window of at most 92 days). */
export function ShortagesPage() {
  usePageMeta({ title: 'Shortages' })
  const [from, setFrom] = useState(() => new Date().toISOString().slice(0, 10))
  const [to, setTo] = useState(() => addDays(new Date().toISOString().slice(0, 10), 60))
  const report = useShortages(from ? `${from}T00:00:00Z` : undefined, to ? `${to}T00:00:00Z` : undefined)

  return (
    <>
      <PageHeader title="Shortages" description="Held and confirmed bookings that exceed usable stock. Times in UTC." />
      <SectionTabs label="Resource screens" tabs={RESOURCE_TABS} />
      <div className="flex flex-wrap gap-3">
        <div className="flex flex-col gap-2">
          <Label htmlFor="shortage-from">From</Label>
          <Input
            id="shortage-from"
            type="date"
            value={from}
            onChange={(e) => {
              setFrom(e.target.value)
            }}
          />
        </div>
        <div className="flex flex-col gap-2">
          <Label htmlFor="shortage-to">To</Label>
          <Input
            id="shortage-to"
            type="date"
            value={to}
            onChange={(e) => {
              setTo(e.target.value)
            }}
          />
        </div>
      </div>
      {report.isError ? (
        <ErrorState error={report.error} onRetry={() => void report.refetch()} />
      ) : !report.data ? (
        <LoadingState label="Checking for shortages…" />
      ) : report.data.items.length === 0 ? (
        <EmptyState title="No shortages" description="Everything booked in this window is in stock." />
      ) : (
        <ul className="flex flex-col gap-3">
          {report.data.items.map((item) => (
            <li key={item.equipmentId} className="rounded-xl border bg-card p-4 text-sm">
              <h2 className="text-base font-medium">
                <Link to={`/admin/resources/${item.equipmentId}`} className="hover:underline">
                  {item.name}
                </Link>{' '}
                <span className="text-muted-foreground">
                  {item.sku} · {item.capacity} usable
                </span>
              </h2>
              <ul className="mt-2 flex flex-col gap-2">
                {item.segments.map((segment) => (
                  <li key={segment.from}>
                    <p>
                      {formatDateTime(segment.from, 'UTC')} – {formatDateTime(segment.to, 'UTC')}:{' '}
                      <span className="font-medium">
                        {segment.shortfall} short ({segment.demand} needed)
                      </span>
                    </p>
                    <p className="text-muted-foreground">
                      {segment.allocations.map((a, i) => (
                        <span key={`${a.eventId}-${String(i)}`}>
                          {i > 0 ? ', ' : ''}
                          {a.eventId ? (
                            <Link to={`/admin/events/${a.eventId}`} className="underline">
                              {a.eventTitle}
                            </Link>
                          ) : (
                            'Another event'
                          )}{' '}
                          × {a.quantity}
                        </span>
                      ))}
                    </p>
                  </li>
                ))}
              </ul>
            </li>
          ))}
        </ul>
      )}
    </>
  )
}
