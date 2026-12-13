import type { ColumnDef } from '@tanstack/react-table'
import { Plus } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Can } from '@/components/can'
import { DataTable } from '@/components/data-table'
import { PageHeader } from '@/components/page-header'
import { Button } from '@/components/ui/button'
import { useUsers } from '@/features/admin/api'
import { PAGE_SIZE, SectionTabs, SelectField } from '@/features/admin/ui'
import { VENUE_TABS } from '@/features/admin/section-links'
import { usePermission } from '@/features/auth/session'
import { useVenues } from '@/features/venues/api'
import type { VenueSummary } from '@/lib/api/types'
import { usePageMeta } from '@/lib/seo'

const columns: ColumnDef<VenueSummary>[] = [
  {
    id: 'name',
    header: 'Venue',
    cell: ({ row }) => (
      <div className="flex flex-col">
        <Link to={`/admin/venues/${row.original.id}`} className="font-medium hover:underline">
          {row.original.name}
        </Link>
        <span className="text-xs text-muted-foreground">
          {row.original.city}, {row.original.country}
        </span>
      </div>
    ),
  },
  { id: 'capacity', header: 'Capacity', cell: ({ row }) => row.original.capacity },
  { id: 'rate', header: 'Per hour', cell: ({ row }) => `${row.original.currency} ${row.original.hourlyRate}` },
  { id: 'state', header: 'State', cell: ({ row }) => (row.original.isActive ? 'Active' : 'Inactive') },
]

/** /admin/venues: the venues the caller manages (administrators: all, filterable by manager). */
export function AdminVenuesPage() {
  usePageMeta({ title: 'Venues' })
  const manages = usePermission('venues.manage')
  const assigns = usePermission('users.manage')
  const [managerId, setManagerId] = useState('')
  const [page, setPage] = useState(1)
  const managers = useUsers({ role: 'VenueManager', pageSize: 100 }, assigns)
  const venues = useVenues({
    page,
    pageSize: PAGE_SIZE,
    sort: 'name',
    ...(manages ? { manageable: true } : {}),
    ...(managerId ? { managerId } : {}),
  })

  return (
    <>
      <PageHeader
        title="Venues"
        description="Venues, their pricing, blocks and managers."
        actions={
          <Can permission="venues.manage">
            <Button asChild>
              <Link to="/admin/venues/new">
                <Plus aria-hidden="true" />
                New venue
              </Link>
            </Button>
          </Can>
        }
      />
      <SectionTabs label="Venue screens" tabs={VENUE_TABS} />
      {assigns ? (
        <SelectField
          label="Manager"
          className="max-w-xs"
          value={managerId}
          onChange={(e) => {
            setManagerId(e.target.value)
            setPage(1)
          }}
        >
          <option value="">Any manager</option>
          {managers.data?.items.map((user) => (
            <option key={user.id} value={user.id}>
              {user.firstName} {user.lastName}
            </option>
          ))}
        </SelectField>
      ) : null}
      <DataTable
        caption="Venues"
        columns={columns}
        data={venues.data?.items}
        isLoading={venues.isPending}
        error={venues.error}
        onRetry={() => void venues.refetch()}
        emptyTitle="No venues"
        getRowId={(row) => row.id}
        {...(venues.data
          ? {
              pagination: {
                page,
                pageSize: PAGE_SIZE,
                totalCount: venues.data.totalCount,
                onPageChange: setPage,
              },
            }
          : {})}
      />
    </>
  )
}
