import { useState } from 'react'
import { Link } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { Pager } from '@/components/pager'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { BookingActions } from '@/features/admin/booking-actions'
import { BookingCalendar } from '@/features/admin/booking-calendar'
import { useNow } from '@/features/admin/use-now'
import {
  addDays,
  dayKey,
  holdCountdown,
  viewDays,
  type CalendarEntry,
  type CalendarView,
} from '@/features/admin/calendar-model'
import { MovementsDialog } from '@/features/admin/movements-dialog'
import { PAGE_SIZE, SectionTabs, SelectField } from '@/features/admin/ui'
import { RESOURCE_TABS } from '@/features/admin/section-links'
import { usePermission } from '@/features/auth/session'
import { runMutation } from '@/features/organizer/feedback'
import {
  useAllocations,
  useConfirmAllocation,
  useExtendAllocationHold,
  useReleaseAllocation,
} from '@/features/resources/api'
import type { AllocationCalendarItem, BookingStatus } from '@/lib/api/types'
import { formatDateTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

const zone = () => Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'

/** /admin/resources/allocations: equipment bookings as a list or a calendar. */
export function AllocationsPage() {
  usePageMeta({ title: 'Allocations' })
  const [mode, setMode] = useState<'list' | 'calendar'>('list')
  return (
    <>
      <PageHeader title="Allocations" description="Equipment booked for events." />
      <SectionTabs label="Resource screens" tabs={RESOURCE_TABS} />
      <div className="flex gap-1" role="group" aria-label="Show as">
        {(['list', 'calendar'] as const).map((option) => (
          <Button
            key={option}
            size="sm"
            variant={mode === option ? 'default' : 'outline'}
            aria-pressed={mode === option}
            onClick={() => {
              setMode(option)
            }}
          >
            {option === 'list' ? 'List' : 'Calendar'}
          </Button>
        ))}
      </div>
      {mode === 'list' ? <AllocationList /> : <AllocationCalendar />}
    </>
  )
}

function AllocationRows({ items }: { items: AllocationCalendarItem[] }) {
  const canConfirm = usePermission('allocations.confirm')
  const now = useNow()
  const confirm = useConfirmAllocation()
  const release = useReleaseAllocation()
  const extend = useExtendAllocationHold()
  const [moving, setMoving] = useState<AllocationCalendarItem | null>(null)
  const busy = confirm.isPending || release.isPending || extend.isPending
  const timeZone = zone()

  return (
    <>
      <ul className="divide-y rounded-xl border bg-card" aria-label="Allocations">
        {items.map((a) => (
          <li key={a.id} className="flex flex-col gap-2 px-4 py-3 lg:flex-row lg:items-center lg:justify-between">
            <div className="text-sm">
              <p className="flex flex-wrap items-center gap-2">
                <span className="font-medium">
                  {a.equipmentName} × {a.quantity}
                </span>
                <StatusBadge domain="booking" status={a.status} />
              </p>
              <p className="text-muted-foreground">
                <Link to={`/admin/events/${a.eventId}`} className="hover:underline">
                  {a.eventTitle}
                </Link>{' '}
                · {formatDateTime(a.from, timeZone)} – {formatDateTime(a.to, timeZone)}
                {a.status === 'Held' && a.holdExpiresAt ? ` · ${holdCountdown(a.holdExpiresAt, now)}` : ''}
              </p>
            </div>
            <div className="flex flex-wrap gap-2">
              <BookingActions
                status={a.status}
                name={`${a.equipmentName} for ${a.eventTitle}`}
                holdExpiresAt={a.holdExpiresAt}
                timeZone={timeZone}
                canConfirm={canConfirm}
                busy={busy}
                onConfirm={() => void runMutation(confirm.mutateAsync({ id: a.id }), 'Allocation confirmed')}
                onExtend={(holdExpiresAt) =>
                  void runMutation(extend.mutateAsync({ id: a.id, holdExpiresAt }), 'Hold extended')
                }
                onRelease={() => void runMutation(release.mutateAsync({ id: a.id }), 'Allocation released')}
              />
              <Button
                size="sm"
                variant="outline"
                aria-label={`Movements of ${a.equipmentName} for ${a.eventTitle}`}
                onClick={() => {
                  setMoving(a)
                }}
              >
                Movements
              </Button>
            </div>
          </li>
        ))}
      </ul>
      {moving ? (
        <MovementsDialog
          allocation={moving}
          onClose={() => {
            setMoving(null)
          }}
        />
      ) : null}
    </>
  )
}

function AllocationList() {
  const [status, setStatus] = useState<BookingStatus | ''>('')
  const [page, setPage] = useState(1)
  const allocations = useAllocations({ page, pageSize: PAGE_SIZE, ...(status ? { status } : {}) })
  return (
    <>
      <SelectField
        label="Status"
        className="max-w-48"
        value={status}
        onChange={(e) => {
          setStatus(e.target.value as BookingStatus | '')
          setPage(1)
        }}
      >
        <option value="">All</option>
        {(['Held', 'Confirmed', 'Released', 'Cancelled'] as const).map((s) => (
          <option key={s} value={s}>
            {s}
          </option>
        ))}
      </SelectField>
      {allocations.isPending ? (
        <LoadingState label="Loading allocations…" />
      ) : allocations.isError ? (
        <ErrorState error={allocations.error} onRetry={() => void allocations.refetch()} />
      ) : allocations.data.items.length === 0 ? (
        <EmptyState title="No allocations" />
      ) : (
        <>
          <AllocationRows items={allocations.data.items} />
          <Pager
            page={page}
            totalPages={allocations.data.totalPages}
            totalCount={allocations.data.totalCount}
            onPageChange={setPage}
          />
        </>
      )}
    </>
  )
}

function AllocationCalendar() {
  const timeZone = zone()
  const [view, setView] = useState<CalendarView>('week')
  const [anchor, setAnchor] = useState(() => dayKey(Date.now(), timeZone))
  const days = viewDays(view, anchor)
  const allocations = useAllocations({
    from: `${addDays(days[0] ?? anchor, -1)}T00:00:00Z`,
    to: `${addDays(days.at(-1) ?? anchor, 2)}T00:00:00Z`,
    pageSize: 100,
  })

  if (allocations.isPending) return <LoadingState label="Loading the calendar…" rows={5} />
  if (allocations.isError) {
    return <ErrorState error={allocations.error} onRetry={() => void allocations.refetch()} />
  }
  const items = allocations.data.items.filter((a) => a.status === 'Held' || a.status === 'Confirmed')
  const entries: CalendarEntry[] = items.map((a) => ({
    id: a.id,
    kind: a.status === 'Held' ? 'Held' : 'Confirmed',
    title: `${a.equipmentName} × ${String(a.quantity)} · ${a.eventTitle}`,
    from: a.from,
    to: a.to,
    holdExpiresAt: a.holdExpiresAt,
  }))
  return (
    <>
      <BookingCalendar
        view={view}
        anchor={anchor}
        entries={entries}
        timeZone={timeZone}
        onChange={(nextView, nextAnchor) => {
          setView(nextView)
          setAnchor(nextAnchor)
        }}
      />
      {items.length > 0 ? <AllocationRows items={items} /> : <EmptyState title="No allocations in this view" />}
    </>
  )
}
