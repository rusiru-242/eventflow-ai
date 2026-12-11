import { useQuery } from '@tanstack/react-query'
import { z } from 'zod'
import { apiGet } from '@/lib/api-client'

export const pingResponseSchema = z.object({
  status: z.string(),
  version: z.string(),
  timestampUtc: z.string(),
})

export type PingResponse = z.infer<typeof pingResponseSchema>

export async function getPing(signal?: AbortSignal): Promise<PingResponse> {
  const data = await apiGet('/api/v1/ping', { signal })
  return pingResponseSchema.parse(data)
}

export function usePing() {
  return useQuery({
    queryKey: ['system', 'ping'],
    queryFn: ({ signal }) => getPing(signal),
  })
}
