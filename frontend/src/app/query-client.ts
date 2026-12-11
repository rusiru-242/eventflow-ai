import { QueryClient } from '@tanstack/react-query'
import { ApiError } from '@/lib/api-client'

export function createQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: {
        // Retry once for network or server errors; a 4xx (401, 403, 404, ...) will not change on retry.
        retry: (failureCount, error) =>
          failureCount < 1 && !(error instanceof ApiError && error.status !== undefined && error.status < 500),
        refetchOnWindowFocus: false,
      },
    },
  })
}
