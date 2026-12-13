import type { ColumnDef, SortingState } from '@tanstack/react-table'
import { CalendarPlus } from 'lucide-react'
import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Can } from '@/components/can'
import { DataTable } from '@/components/data-table'
import { PageHeader } from '@/components/page-header'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { useMyEvents } from '@/features/events/api'
import { selectClass } from '@/features/organizer/ui'
import type { EventStatus, EventSummary } from '@/lib/api/types'
import { formatDateTime, relativeTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'
import { STATUS_TONES, statusLabel } from '@/lib/statuses'

const PAGE_SIZE = 20
/** The API's allow-list for /events/mine (EventService.MineSortFields). */
const SORTABLE = new Set(['updatedAt', 'createdAt', 'startsAt', 'title'])
const STATUSES = Object.keys(STATUS_TONES.event) as EventStatus[]

const columns: ColumnDef<EventSummary>[] = [
  {
    id: 'title',
    accessorKey: 'title',
    header: 'Event',
    cell: ({ row }) => (
      <div className="flex flex-col">
        <Link to={`/organizer/events/${row.original.id}`} className="font-medium hover:underline">
          {row.original.title}
        </Link>
        <span className="text-xs text-muted-foreground">{row.original.category.name}</span>
      </div>
    ),
  },
  {
    id: 'status',
    header: 'Status',
    enableSorting: false,
    cell: ({ row }) => <StatusBadge domain="event" status={row.original.status} />,
  },
  {
    id: 'startsAt',
    accessorKey: 'startsAt',
    header: 'Starts',
    cell: ({ row }) =>
      row.original.startsAt ? formatDateTime(row.original.startsAt, row.original.timeZone) : 'No dates yet',
  },
  {
    id: 'updatedAt',
    accessorKey: 'updatedAt',
    header: 'Updated',
    cell: ({ row }) => <time dateTime={row.original.updatedAt}>{relativeTime(row.original.updatedAt)}</time>,
  },
]

function parseSort(value: string | null): SortingState {
  const [field, direction] = (value ?? 'updatedAt:desc').split(':')
  return field && SORTABLE.has(field) ? [{ id: field, desc: direction !== 'asc' }] : [{ id: 'updatedAt', desc: true }]
}

/** /organizer/events: the organizer's events, filtered by status, sorted and paged by the API. */
export function MyEventsPage() {
  usePageMeta({ title: 'My events' })
  const [params, setParams] = useSearchParams()
  const [page, setPage] = useState(1)
  const status = STATUSES.find((s) => s === params.get('status'))
  const sorting = parseSort(params.get('sort'))
  const sort = sorting[0] ? `${sorting[0].id}:${sorting[0].desc ? 'desc' : 'asc'}` : undefined
  const events = useMyEvents({
    page,
    pageSize: PAGE_SIZE,
    ...(status ? { status } : {}),
    ...(sort ? { sort } : {}),
  })

  const update = (key: string, value: string | undefined) => {
    const next = new URLSearchParams(params)
    if (value) next.set(key, value)
    else next.delete(key)
    setParams(next, { replace: true })
    setPage(1)
  }

  return (
    <>
      <PageHeader
        title="My events"
        description="Every event you organize. Open one to plan its venue, resources, budget and approvals."
        actions={
          <Can permission="events.create">
            <Button asChild>
              <Link to="/organizer/events/new">
                <CalendarPlus aria-hidden="true" />
                New event
              </Link>
            </Button>
          </Can>
        }
      />
      <div className="flex flex-wrap items-end gap-3">
        <div className="flex flex-col gap-2">
          <Label htmlFor="status-filter">Status</Label>
          <select
            id="status-filter"
            className={selectClass}
            value={status ?? ''}
            onChange={(e) => {
              update('status', e.target.value || undefined)
            }}
          >
            <option value="">All statuses</option>
            {STATUSES.map((value) => (
              <option key={value} value={value}>
                {statusLabel(value)}
              </option>
            ))}
          </select>
        </div>
      </div>
      <DataTable
        caption="My events"
        columns={columns}
        data={events.data?.items}
        isLoading={events.isPending}
        error={events.error}
        onRetry={() => void events.refetch()}
        emptyTitle={status ? `No ${statusLabel(status).toLowerCase()} events` : 'No events yet'}
        emptyDescription={status ? 'Try another status.' : 'Create an event to start planning.'}
        sorting={sorting}
        onSortingChange={(updater) => {
          const next = typeof updater === 'function' ? updater(sorting) : updater
          const first = next[0]
          update('sort', first ? `${first.id}:${first.desc ? 'desc' : 'asc'}` : undefined)
        }}
        getRowId={(row) => row.id}
        {...(events.data
          ? { pagination: { page, pageSize: PAGE_SIZE, totalCount: events.data.totalCount, onPageChange: setPage } }
          : {})}
      />
    </>
  )
}
