import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render } from '@testing-library/react'
import { StrictMode } from 'react'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import { routes } from '@/app/router'
import { SessionBootstrap } from '@/features/auth/session-bootstrap'

/** Renders the real route table at `path`, optionally with the app-load silent refresh. */
export function renderApp(path: string, { bootstrap = false }: { bootstrap?: boolean } = {}) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  const app = (
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
    </QueryClientProvider>
  )

  const result = render(<StrictMode>{bootstrap ? <SessionBootstrap>{app}</SessionBootstrap> : app}</StrictMode>)
  return { ...result, router }
}
