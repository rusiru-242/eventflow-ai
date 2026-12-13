import type { ColumnDef, SortingState } from '@tanstack/react-table'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { DataTable } from '@/components/data-table'
import { PageHeader } from '@/components/page-header'
import { StatusBadge } from '@/components/status-badge'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { useAllEvents } from '@/features/admin/api'
import { dayBound } from '@/features/admin/labels'
import { PAGE_SIZE, SelectField } from '@/features/admin/ui'
import { useEventCategories } from '@/features/events/api'
import type { EventAdminSummary, EventStatus } from '@/lib/api/types'
import { formatDateTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'
import { STATUS_TONES, statusLabel } from '@/lib/statuses'

const STATUSES = Object.keys(STATUS_TONES.event) as EventStatus[]

const columns: ColumnDef<EventAdminSummary>[] = [
  {
    id: 'title',
    accessorKey: 'title',
    header: 'Event',
    cell: ({ row }) => (
      <div className="flex flex-col">
        <Link to={`/admin/events/${row.original.id}`} className="font-medium hover:underline">
          {row.original.title}
        </Link>
        <span className="text-xs text-muted-foreground">
          {row.original.category.name} · {row.original.organizerName ?? 'Unknown organizer'}
        </span>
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
    cell: ({ row }) => formatDateTime(row.original.updatedAt, row.original.timeZone),
  },
]

/** /admin/events: every event on the platform. */
export function AllEventsPage() {
  usePageMeta({ title: 'All events' })
  const [filters, setFilters] = useState({ q: '', status: '', category: '', from: '', to: '' })
  const [page, setPage] = useState(1)
  const [sorting, setSorting] = useState<SortingState>([{ id: 'updatedAt', desc: true }])
  const categories = useEventCategories()
  const sort = sorting[0]
  const from = dayBound(filters.from, false)
  const to = dayBound(filters.to, true)
  const events = useAllEvents({
    page,
    pageSize: PAGE_SIZE,
    ...(filters.q.trim() ? { q: filters.q.trim() } : {}),
    ...(filters.status ? { status: filters.status as EventStatus } : {}),
    ...(filters.category ? { category: filters.category } : {}),
    ...(from ? { from } : {}),
    ...(to ? { to } : {}),
    ...(sort ? { sort: `${sort.id}:${sort.desc ? 'desc' : 'asc'}` } : {}),
  })

  const change = (key: keyof typeof filters, value: string) => {
    setFilters((f) => ({ ...f, [key]: value }))
    setPage(1)
  }

  return (
    <>
      <PageHeader title="All events" description="Every organizer's events." />
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <div className="flex flex-col gap-2">
          <Label htmlFor="event-search">Search</Label>
          <Input
            id="event-search"
            type="search"
            placeholder="Title"
            value={filters.q}
            onChange={(e) => {
              change('q', e.target.value)
            }}
          />
        </div>
        <SelectField
          label="Status"
          value={filters.status}
          onChange={(e) => {
            change('status', e.target.value)
          }}
        >
          <option value="">All statuses</option>
          {STATUSES.map((status) => (
            <option key={status} value={status}>
              {statusLabel(status)}
            </option>
          ))}
        </SelectField>
        <SelectField
          label="Category"
          value={filters.category}
          onChange={(e) => {
            change('category', e.target.value)
          }}
        >
          <option value="">All categories</option>
          {categories.data?.map((category) => (
            <option key={category.id} value={category.slug}>
              {category.name}
            </option>
          ))}
        </SelectField>
        {(['from', 'to'] as const).map((key) => (
          <div key={key} className="flex flex-col gap-2">
            <Label htmlFor={`event-${key}`}>{key === 'from' ? 'Starts from' : 'Starts until'}</Label>
            <Input
              id={`event-${key}`}
              type="date"
              value={filters[key]}
              onChange={(e) => {
                change(key, e.target.value)
              }}
            />
          </div>
        ))}
      </div>
      <DataTable
        caption="All events"
        columns={columns}
        data={events.data?.items}
        isLoading={events.isPending}
        error={events.error}
        onRetry={() => void events.refetch()}
        emptyTitle="No events match"
        sorting={sorting}
        onSortingChange={setSorting}
        getRowId={(row) => row.id}
        {...(events.data
          ? {
              pagination: {
                page,
                pageSize: PAGE_SIZE,
                totalCount: events.data.totalCount,
                onPageChange: setPage,
              },
            }
          : {})}
      />
    </>
  )
}
