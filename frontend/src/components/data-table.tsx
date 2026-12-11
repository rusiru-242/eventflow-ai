import {
  flexRender,
  getCoreRowModel,
  useReactTable,
  type ColumnDef,
  type OnChangeFn,
  type Row,
  type SortingState,
} from '@tanstack/react-table'
import { ArrowDown, ArrowUp, ArrowUpDown, ChevronLeft, ChevronRight } from 'lucide-react'
import type { ReactNode } from 'react'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'

export interface ServerPagination {
  /** 1-based, like the API's `page`. */
  page: number
  pageSize: number
  totalCount: number
  onPageChange: (page: number) => void
}

interface DataTableProps<TData> {
  columns: ColumnDef<TData>[]
  data: readonly TData[] | undefined
  /** Accessible name of the table. */
  caption: string
  isLoading?: boolean
  error?: unknown
  onRetry?: () => void
  emptyTitle?: string
  emptyDescription?: ReactNode
  /** Server-side sorting: the table reports clicks, the caller refetches. */
  sorting?: SortingState
  onSortingChange?: OnChangeFn<SortingState>
  /** Server-side pagination (the API returns one page and the total). */
  pagination?: ServerPagination
  /** Actions shown at the end of each row (e.g. a dropdown menu). */
  rowActions?: (row: Row<TData>) => ReactNode
  getRowId?: (row: TData, index: number) => string
}

/**
 * Table for API data: loading, error and empty states, sortable headers and server-side pagination.
 * Sorting and paging are "manual": the API does them, this component only reports the user's choice.
 */
export function DataTable<TData>({
  columns,
  data,
  caption,
  isLoading = false,
  error,
  onRetry,
  emptyTitle = 'Nothing here yet',
  emptyDescription,
  sorting,
  onSortingChange,
  pagination,
  rowActions,
  getRowId,
}: DataTableProps<TData>) {
  const allColumns: ColumnDef<TData>[] = rowActions
    ? [
        ...columns,
        {
          id: 'actions',
          header: () => <span className="sr-only">Actions</span>,
          cell: ({ row }) => <div className="flex justify-end">{rowActions(row)}</div>,
          enableSorting: false,
        },
      ]
    : columns

  // eslint-disable-next-line react-hooks/incompatible-library -- TanStack Table returns non-memoizable functions by design.
  const table = useReactTable<TData>({
    data: (data ?? []) as TData[],
    columns: allColumns,
    getCoreRowModel: getCoreRowModel(),
    manualSorting: true,
    manualPagination: true,
    enableSorting: Boolean(onSortingChange),
    state: { sorting: sorting ?? [] },
    ...(onSortingChange ? { onSortingChange } : {}),
    ...(getRowId ? { getRowId } : {}),
  })

  const body = () => {
    if (isLoading) {
      return (
        <TableRow>
          <TableCell colSpan={allColumns.length} className="p-0">
            <LoadingState label="Loading rows…" />
          </TableCell>
        </TableRow>
      )
    }
    if (error) {
      return (
        <TableRow>
          <TableCell colSpan={allColumns.length} className="p-0">
            <ErrorState error={error} {...(onRetry ? { onRetry } : {})} />
          </TableCell>
        </TableRow>
      )
    }
    if (table.getRowModel().rows.length === 0) {
      return (
        <TableRow>
          <TableCell colSpan={allColumns.length} className="p-0">
            <EmptyState title={emptyTitle} description={emptyDescription} />
          </TableCell>
        </TableRow>
      )
    }
    return table.getRowModel().rows.map((row) => (
      <TableRow key={row.id}>
        {row.getVisibleCells().map((cell) => (
          <TableCell key={cell.id}>{flexRender(cell.column.columnDef.cell, cell.getContext())}</TableCell>
        ))}
      </TableRow>
    ))
  }

  const pageCount = pagination ? Math.max(1, Math.ceil(pagination.totalCount / pagination.pageSize)) : 1

  return (
    <div className="flex flex-col gap-3">
      <div className="overflow-hidden rounded-xl border bg-card">
        <Table aria-label={caption}>
          <TableHeader>
            {table.getHeaderGroups().map((group) => (
              <TableRow key={group.id}>
                {group.headers.map((header) => {
                  const sorted = header.column.getIsSorted()
                  const content = header.isPlaceholder
                    ? null
                    : flexRender(header.column.columnDef.header, header.getContext())
                  return (
                    <TableHead
                      key={header.id}
                      aria-sort={sorted === 'asc' ? 'ascending' : sorted === 'desc' ? 'descending' : undefined}
                    >
                      {header.column.getCanSort() ? (
                        <Button
                          variant="ghost"
                          size="sm"
                          className="-ml-3"
                          onClick={header.column.getToggleSortingHandler()}
                        >
                          {content}
                          {sorted === 'asc' ? (
                            <ArrowUp aria-hidden="true" />
                          ) : sorted === 'desc' ? (
                            <ArrowDown aria-hidden="true" />
                          ) : (
                            <ArrowUpDown aria-hidden="true" className="opacity-50" />
                          )}
                        </Button>
                      ) : (
                        content
                      )}
                    </TableHead>
                  )
                })}
              </TableRow>
            ))}
          </TableHeader>
          <TableBody>{body()}</TableBody>
        </Table>
      </div>
      {pagination && !isLoading && !error && pagination.totalCount > 0 ? (
        <nav aria-label="Pagination" className="flex items-center justify-between gap-3 text-sm">
          <p className="text-muted-foreground">
            Page {pagination.page} of {pageCount} · {pagination.totalCount} total
          </p>
          <div className="flex gap-2">
            <Button
              variant="outline"
              size="sm"
              disabled={pagination.page <= 1}
              onClick={() => {
                pagination.onPageChange(pagination.page - 1)
              }}
            >
              <ChevronLeft aria-hidden="true" />
              Previous
            </Button>
            <Button
              variant="outline"
              size="sm"
              disabled={pagination.page >= pageCount}
              onClick={() => {
                pagination.onPageChange(pagination.page + 1)
              }}
            >
              Next
              <ChevronRight aria-hidden="true" />
            </Button>
          </div>
        </nav>
      ) : null}
    </div>
  )
}
