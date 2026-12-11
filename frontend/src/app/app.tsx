import { QueryClientProvider } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { RouterProvider } from 'react-router-dom'
import { createQueryClient } from '@/app/query-client'
import { router } from '@/app/router'
import { SessionBootstrap } from '@/features/auth/session-bootstrap'
import { startThemeSync } from '@/lib/theme'

export function App() {
  const [queryClient] = useState(createQueryClient)
  useEffect(() => startThemeSync(), [])

  return (
    <QueryClientProvider client={queryClient}>
      <SessionBootstrap>
        <RouterProvider router={router} />
      </SessionBootstrap>
    </QueryClientProvider>
  )
}
