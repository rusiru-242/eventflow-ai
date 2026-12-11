import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ComingSoon } from '@/components/coming-soon'
import { ErrorState } from '@/components/states'
import { ApiError } from '@/lib/api-client'

describe('ErrorState', () => {
  it('shows the ProblemDetails title and detail as text and retries', async () => {
    const onRetry = vi.fn()
    const error = new ApiError('The event could not be loaded.', 409, {
      detail: '<img src=x onerror=alert(1)> was not expected.',
    })
    render(<ErrorState error={error} onRetry={onRetry} />)

    const alert = screen.getByRole('alert')
    expect(alert).toHaveTextContent('The event could not be loaded.')
    expect(alert).toHaveTextContent('<img src=x onerror=alert(1)> was not expected.')
    expect(alert.querySelector('img')).toBeNull()

    await userEvent.setup().click(screen.getByRole('button', { name: 'Retry' }))
    expect(onRetry).toHaveBeenCalledOnce()
  })

  it('caps a long detail and hides unknown errors behind a generic message', () => {
    const { unmount } = render(<ErrorState error={new ApiError('Failed', 500, { detail: 'x'.repeat(1000) })} />)
    expect(screen.getByText('x'.repeat(300))).toBeInTheDocument()
    unmount()

    render(<ErrorState error={new TypeError('secret stack details')} />)
    expect(screen.getByRole('alert')).toHaveTextContent('Something went wrong. Try again.')
    expect(screen.queryByText(/secret stack/)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument()
  })
})

describe('ComingSoon', () => {
  it('names the phase that builds the page', () => {
    render(<ComingSoon phase={10} />)
    expect(screen.getByText('This page is built in Phase 10 — Organizer Portal')).toBeInTheDocument()
    expect(screen.queryByText(/AI assistance/)).not.toBeInTheDocument()
  })

  it('names the phase that adds AI assistance', () => {
    render(<ComingSoon phase={10} aiPhase={14} />)
    expect(screen.getByText(/AI assistance arrives in Phase 14/)).toBeInTheDocument()
  })
})
