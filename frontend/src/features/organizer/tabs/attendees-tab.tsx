import type { ColumnDef } from '@tanstack/react-table'
import { Download, Loader2 } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { DataTable } from '@/components/data-table'
import { Section } from '@/components/section'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { downloadAttendeeExport } from '@/features/organizer/api'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { toastMutationError } from '@/features/organizer/feedback'
import { selectClass } from '@/features/organizer/ui'
import { useAttendees } from '@/features/registrations/api'
import { ApiError } from '@/lib/api-client'
import type { Attendee, RegistrationStatus } from '@/lib/api/types'
import { formatDateTime } from '@/lib/dates'

const PAGE_SIZE = 25

export function AttendeesTab({ event }: TabProps) {
  const [page, setPage] = useState(1)
  const [q, setQ] = useState('')
  const [status, setStatus] = useState<RegistrationStatus | ''>('')
  const [exporting, setExporting] = useState(false)
  const attendees = useAttendees(event.id, {
    page,
    pageSize: PAGE_SIZE,
    ...(q.trim() ? { q: q.trim() } : {}),
    ...(status ? { status } : {}),
  })

  const columns: ColumnDef<Attendee>[] = [
    { id: 'name', header: 'Name', cell: ({ row }) => `${row.original.firstName} ${row.original.lastName}` },
    { id: 'ticket', header: 'Ticket type', cell: ({ row }) => row.original.ticketTypeName },
    {
      id: 'status',
      header: 'Status',
      cell: ({ row }) => <StatusBadge domain="registration" status={row.original.status} />,
    },
    {
      id: 'registered',
      header: 'Registered',
      cell: ({ row }) => formatDateTime(row.original.registeredAt, event.timeZone),
    },
    {
      id: 'checkedIn',
      header: 'Checked in',
      cell: ({ row }) => (row.original.checkedInAt ? formatDateTime(row.original.checkedInAt, event.timeZone) : '—'),
    },
  ]

  const exportCsv = async () => {
    setExporting(true)
    try {
      const name = await downloadAttendeeExport(event.id)
      toast.success(`Downloaded ${name}.`)
    } catch (error) {
      if (error instanceof ApiError && error.status === 429) {
        toast.error('Too many exports.', {
          description: `Try again in ${String(error.retryAfterSeconds ?? 60)} seconds.`,
        })
      } else {
        toastMutationError(error)
      }
    } finally {
      setExporting(false)
    }
  }

  return (
    <Section
      title="Attendees"
      description="Everyone registered for this event. The CSV export leaves out e-mail addresses."
      actions={
        <Button variant="outline" onClick={() => void exportCsv()} disabled={exporting}>
          {exporting ? <Loader2 className="animate-spin" aria-hidden="true" /> : <Download aria-hidden="true" />}
          Export CSV
        </Button>
      }
    >
      <div className="flex flex-wrap items-end gap-3">
        <div className="flex flex-col gap-2">
          <Label htmlFor="attendee-search">Search</Label>
          <Input
            id="attendee-search"
            placeholder="Name"
            value={q}
            onChange={(e) => {
              setQ(e.target.value)
              setPage(1)
            }}
          />
        </div>
        <div className="flex flex-col gap-2">
          <Label htmlFor="attendee-status">Status</Label>
          <select
            id="attendee-status"
            className={selectClass}
            value={status}
            onChange={(e) => {
              setStatus(e.target.value as RegistrationStatus | '')
              setPage(1)
            }}
          >
            <option value="">All</option>
            <option value="Registered">Registered</option>
            <option value="Cancelled">Cancelled</option>
          </select>
        </div>
      </div>
      <DataTable
        caption="Attendees"
        columns={columns}
        data={attendees.data?.items}
        isLoading={attendees.isPending}
        error={attendees.error}
        onRetry={() => void attendees.refetch()}
        emptyTitle="No attendees yet"
        emptyDescription="Registrations appear here once the event is published."
        getRowId={(row) => row.registrationId}
        {...(attendees.data
          ? { pagination: { page, pageSize: PAGE_SIZE, totalCount: attendees.data.totalCount, onPageChange: setPage } }
          : {})}
      />
    </Section>
  )
}
