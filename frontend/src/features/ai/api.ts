import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import { toQuery, type AiRunDetail, type AiRunPage, type AiWorkflowStatus } from '@/lib/api/types'

/** How often a queued or running run is asked for its progress. */
const POLL_MS = 2000

export const isActiveRun = (status: AiWorkflowStatus) => status === 'Queued' || status === 'Running'

export interface AiRunsParams {
  page?: number
  pageSize?: number
  status?: AiWorkflowStatus
  eventId?: string
}

export function useAiRuns(params: AiRunsParams, enabled = true) {
  return useQuery({
    queryKey: queryKeys.aiRuns.list({ ...params }),
    queryFn: ({ signal }) => apiRequest<AiRunPage>(`/api/v1/ai/runs${toQuery({ ...params })}`, { signal }),
    enabled,
    placeholderData: keepPreviousData,
    refetchInterval: (query) => (query.state.data?.items.some((run) => isActiveRun(run.status)) ? POLL_MS : false),
  })
}

export function useAiRun(id: string | undefined) {
  return useQuery({
    queryKey: queryKeys.aiRuns.detail(id ?? ''),
    queryFn: ({ signal }) => apiRequest<AiRunDetail>(`/api/v1/ai/runs/${encodeURIComponent(id ?? '')}`, { signal }),
    enabled: Boolean(id),
    refetchInterval: (query) => (query.state.data && isActiveRun(query.state.data.run.status) ? POLL_MS : false),
  })
}

/** Cancel a queued or running run, or queue a failed one again. */
export function useAiRunAction() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, action }: { id: string; action: 'cancel' | 'retry' }) =>
      apiRequest<AiRunDetail>(`/api/v1/ai/runs/${encodeURIComponent(id)}/${action}`, { method: 'POST' }),
    onSettled: () => queryClient.invalidateQueries({ queryKey: queryKeys.aiRuns.all }),
  })
}
