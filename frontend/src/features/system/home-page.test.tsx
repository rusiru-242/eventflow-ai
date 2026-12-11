import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import { describe, expect, it, vi } from 'vitest'
import { routes } from '@/app/router'

function renderApp() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createMemoryRouter(routes, { initialEntries: ['/'] })
  return render(
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  )
}

describe('Home page smoke test', () => {
  it('renders the title and the ping result when the API responds', async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ status: 'ok', version: '0.1.0', timestampUtc: '2026-01-01T00:00:00Z' }), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )
    vi.stubGlobal('fetch', fetchMock)

    renderApp()

    expect(screen.getByRole('heading', { name: 'EventFlow AI' })).toBeInTheDocument()
    expect(await screen.findByText(/API status: ok/)).toBeInTheDocument()
    expect(screen.getByText(/Version 0\.1\.0/)).toBeInTheDocument()
    expect(fetchMock).toHaveBeenCalledWith('http://localhost:5000/api/v1/ping', expect.anything())
  })

  it('shows an error state when the API is unreachable', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')))

    renderApp()

    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to reach the EventFlow API.')
    expect(screen.getByRole('button', { name: /retry/i })).toBeInTheDocument()
  })
})
