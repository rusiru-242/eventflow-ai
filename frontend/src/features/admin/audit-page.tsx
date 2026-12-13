import type { ColumnDef, SortingState } from '@tanstack/react-table'
import { Download, Loader2 } from 'lucide-react'
import { useMemo, useState } from 'react'
import { toast } from 'sonner'
import { DataTable } from '@/components/data-table'
import { PageHeader } from '@/components/page-header'
import { ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle } from '@/components/ui/sheet'
import { downloadAuditLog, useAuditEntry, useAuditLogs, type AuditParams } from '@/features/admin/api'
import { ChangeTable } from '@/features/admin/change-table'
import { dayBound } from '@/features/admin/labels'
import { Facts, PAGE_SIZE, SelectField } from '@/features/admin/ui'
import { toastMutationError } from '@/features/organizer/feedback'
import type { AuditLogItem } from '@/lib/api/types'
import { usePageMeta } from '@/lib/seo'

const utc = (iso: string) => `${iso.slice(0, 19).replace('T', ' ')} UTC`

const EMPTY = { action: '', entityType: '', entityId: '', actorId: '', actorType: '', from: '', to: '' }
type Filters = typeof EMPTY

function auditParams(filters: Filters): AuditParams {
  const text = (value: string) => value.trim() || undefined
  const params = {
    action: text(filters.action),
    entityType: text(filters.entityType),
    entityId: text(filters.entityId),
    actorId: text(filters.actorId),
    actorType: text(filters.actorType),
    from: dayBound(filters.from, false),
    to: dayBound(filters.to, true),
  }
  return Object.fromEntries(Object.entries(params).filter(([, v]) => v !== undefined))
}

const TEXT_FILTERS = [
  ['action', 'Action', 'e.g. user.locked'],
  ['entityType', 'Entity type', 'e.g. User'],
  ['entityId', 'Entity id', ''],
  ['actorId', 'Actor id', ''],
] as const

/** /admin/audit-logs: who did what. Read-only; the export needs a date range. */
export function AuditLogsPage() {
  usePageMeta({ title: 'Audit logs' })
  const [filters, setFilters] = useState<Filters>(EMPTY)
  const [page, setPage] = useState(1)
  const [sorting, setSorting] = useState<SortingState>([{ id: 'occurredAt', desc: true }])
  const [open, setOpen] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)
  const logs = useAuditLogs({
    ...auditParams(filters),
    page,
    pageSize: PAGE_SIZE,
    sort: `occurredAt:${sorting[0]?.desc === false ? 'asc' : 'desc'}`,
  })

  const columns = useMemo<ColumnDef<AuditLogItem>[]>(
    () => [
      {
        id: 'occurredAt',
        accessorKey: 'occurredAt',
        header: 'When',
        cell: ({ row }) => <time dateTime={row.original.occurredAt}>{utc(row.original.occurredAt)}</time>,
      },
      {
        id: 'actor',
        header: 'Actor',
        enableSorting: false,
        cell: ({ row }) => row.original.actorName ?? row.original.actorType,
      },
      {
        id: 'action',
        header: 'Action',
        enableSorting: false,
        cell: ({ row }) => (
          <Button
            variant="link"
            className="h-auto p-0"
            onClick={() => {
              setOpen(row.original.id)
            }}
          >
            {row.original.action}
          </Button>
        ),
      },
      {
        id: 'entity',
        header: 'Entity',
        enableSorting: false,
        cell: ({ row }) => (
          <span className="text-xs">
            {row.original.entityType} <span className="text-muted-foreground">{row.original.entityId}</span>
          </span>
        ),
      },
    ],
    [],
  )

  const change = (key: keyof Filters, value: string) => {
    setFilters((f) => ({ ...f, [key]: value }))
    setPage(1)
  }

  const exportCsv = async () => {
    setExporting(true)
    try {
      toast.success(`Downloaded ${await downloadAuditLog(auditParams(filters))}`)
    } catch (error) {
      toastMutationError(error)
    } finally {
      setExporting(false)
    }
  }

  return (
    <>
      <PageHeader
        title="Audit logs"
        description="Times and date filters are UTC."
        actions={
          <div className="flex flex-col items-start gap-1 sm:items-end">
            <Button
              variant="outline"
              disabled={!filters.from || !filters.to || exporting}
              onClick={() => void exportCsv()}
            >
              {exporting ? <Loader2 className="animate-spin" aria-hidden="true" /> : <Download aria-hidden="true" />}
              Export CSV
            </Button>
            <span className="text-xs text-muted-foreground">Choose From and To (at most 31 days) to export.</span>
          </div>
        }
      />
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        {TEXT_FILTERS.map(([key, label, placeholder]) => (
          <div key={key} className="flex flex-col gap-2">
            <Label htmlFor={`audit-${key}`}>{label}</Label>
            <Input
              id={`audit-${key}`}
              placeholder={placeholder}
              value={filters[key]}
              onChange={(e) => {
                change(key, e.target.value)
              }}
            />
          </div>
        ))}
        <SelectField
          label="Actor type"
          value={filters.actorType}
          onChange={(e) => {
            change('actorType', e.target.value)
          }}
        >
          <option value="">Any</option>
          <option value="User">User</option>
          <option value="System">System</option>
          <option value="AIService">AI service</option>
        </SelectField>
        {(['from', 'to'] as const).map((key) => (
          <div key={key} className="flex flex-col gap-2">
            <Label htmlFor={`audit-${key}`}>{key === 'from' ? 'From' : 'To'}</Label>
            <Input
              id={`audit-${key}`}
              type="date"
              value={filters[key]}
              onChange={(e) => {
                change(key, e.target.value)
              }}
            />
          </div>
        ))}
        <div className="flex items-end">
          <Button
            variant="ghost"
            onClick={() => {
              setFilters(EMPTY)
              setPage(1)
            }}
          >
            Clear filters
          </Button>
        </div>
      </div>
      <DataTable
        caption="Audit log"
        columns={columns}
        data={logs.data?.items}
        isLoading={logs.isPending}
        error={logs.error}
        onRetry={() => void logs.refetch()}
        emptyTitle="No entries match"
        sorting={sorting}
        onSortingChange={setSorting}
        getRowId={(row) => row.id}
        {...(logs.data
          ? {
              pagination: {
                page,
                pageSize: PAGE_SIZE,
                totalCount: logs.data.totalCount,
                onPageChange: setPage,
              },
            }
          : {})}
      />
      <EntryDrawer
        id={open}
        onClose={() => {
          setOpen(null)
        }}
      />
    </>
  )
}

function EntryDrawer({ id, onClose }: { id: string | null; onClose: () => void }) {
  const entry = useAuditEntry(id)
  return (
    <Sheet
      open={id !== null}
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
    >
      <SheetContent className="w-full overflow-y-auto sm:max-w-xl">
        <SheetHeader>
          <SheetTitle>{entry.data?.action ?? 'Audit entry'}</SheetTitle>
          <SheetDescription>Recorded details of one action.</SheetDescription>
        </SheetHeader>
        <div className="flex flex-col gap-4 px-4 pb-6">
          {entry.isError ? (
            <ErrorState error={entry.error} onRetry={() => void entry.refetch()} />
          ) : entry.data ? (
            <>
              <Facts
                rows={[
                  ['When', utc(entry.data.occurredAt)],
                  ['Actor', entry.data.actorName ?? entry.data.actorType],
                  ['Entity', `${entry.data.entityType} ${entry.data.entityId}`],
                  ['IP address', entry.data.ipAddress ?? '—'],
                  ['Correlation id', entry.data.correlationId ?? '—'],
                ]}
              />
              <ChangeTable changes={entry.data.changes} />
            </>
          ) : (
            <LoadingState label="Loading the entry…" />
          )}
        </div>
      </SheetContent>
    </Sheet>
  )
}
