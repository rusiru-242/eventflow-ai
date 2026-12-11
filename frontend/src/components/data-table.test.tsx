import type { ColumnDef } from '@tanstack/react-table'
import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { DataTable } from '@/components/data-table'
import { ApiError } from '@/lib/api-client'

interface Row {
  id: string
  name: string
}

const columns: ColumnDef<Row>[] = [{ accessorKey: 'name', header: 'Name' }]

describe('DataTable', () => {
  it('shows a loading state', () => {
    render(<DataTable caption="Venues" columns={columns} data={undefined} isLoading />)
    expect(screen.getByRole('status')).toHaveTextContent('Loading rows…')
  })

  it('shows the API error with a retry button', async () => {
    const onRetry = vi.fn()
    render(
      <DataTable
        caption="Venues"
        columns={columns}
        data={undefined}
        error={new ApiError('Venues are unavailable.', 503)}
        onRetry={onRetry}
      />,
    )
    expect(screen.getByRole('alert')).toHaveTextContent('Venues are unavailable.')
    await userEvent.setup().click(screen.getByRole('button', { name: 'Retry' }))
    expect(onRetry).toHaveBeenCalledOnce()
  })

  it('shows the empty state', () => {
    render(<DataTable caption="Venues" columns={columns} data={[]} emptyTitle="No venues yet" />)
    expect(screen.getByText('No venues yet')).toBeInTheDocument()
  })

  it('renders rows, row actions, sorting and server-side pagination', async () => {
    const user = userEvent.setup()
    const onSortingChange = vi.fn()
    const onPageChange = vi.fn()
    render(
      <DataTable
        caption="Venues"
        columns={columns}
        data={[
          { id: 'a', name: 'Hall A' },
          { id: 'b', name: 'Hall B' },
        ]}
        getRowId={(row) => row.id}
        sorting={[]}
        onSortingChange={onSortingChange}
        pagination={{ page: 2, pageSize: 2, totalCount: 7, onPageChange }}
        rowActions={(row) => <button type="button">Edit {row.original.name}</button>}
      />,
    )

    const table = screen.getByRole('table', { name: 'Venues' })
    expect(within(table).getAllByRole('row')).toHaveLength(3)
    expect(within(table).getByRole('button', { name: 'Edit Hall B' })).toBeInTheDocument()

    await user.click(within(table).getByRole('button', { name: /Name/ }))
    expect(onSortingChange).toHaveBeenCalled()

    await user.click(screen.getByRole('button', { name: /Next/ }))
    expect(onPageChange).toHaveBeenCalledWith(3)
    await user.click(screen.getByRole('button', { name: /Previous/ }))
    expect(onPageChange).toHaveBeenCalledWith(1)
  })
})
