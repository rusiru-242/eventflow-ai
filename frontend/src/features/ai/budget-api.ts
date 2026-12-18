import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import {
  idempotencyKeyFor,
  type AiWorkflow,
  type ApprovalAssistance,
  type BudgetCheck,
  type BudgetFixApplyResponse,
  type WorkflowCancelResponse,
  type WorkflowStartResponse,
} from '@/lib/api/types'

/** How often a queued or running run is asked again. */
const POLL_MS = 2000

/** `rules`: always the rule-based check. `latest`: the latest validated AI advice when it still matches the budget. */
export type BudgetSource = 'rules' | 'latest'

export const isAiBusy = (state: string | undefined) => state === 'queued' || state === 'running'

const base = (eventId: string) => `/api/v1/events/${encodeURIComponent(eventId)}`

export function useBudgetCheck(eventId: string, source: BudgetSource, enabled = true) {
  return useQuery({
    queryKey: queryKeys.budgetCheck(eventId, source),
    queryFn: ({ signal }) => apiRequest<BudgetCheck>(`${base(eventId)}/budget-check/?source=${source}`, { signal }),
    enabled,
    refetchInterval: (query) => (isAiBusy(query.state.data?.ai.state) ? POLL_MS : false),
  })
}

function useRefreshBudget(eventId: string) {
  const queryClient = useQueryClient()
  return () => {
    void queryClient.invalidateQueries({ queryKey: ['budget-check', eventId] })
    void queryClient.invalidateQueries({ queryKey: ['ai-workflow', eventId] })
  }
}

/** Asks the budget agent to explain and rank. 409 `no-candidates`, 409 while a budget run is active, 429, 501. */
export function useQueueBudgetRun(eventId: string) {
  const refresh = useRefreshBudget(eventId)
  return useMutation({
    mutationFn: () =>
      apiRequest<{ runId: string; fixes: number; failingRules: number }>(`${base(eventId)}/budget-check/runs`, {
        method: 'POST',
        body: {},
      }),
    onSettled: refresh,
  })
}

export interface ApplyFixVariables {
  fixId: string
  fingerprint: string
}

/** Applies one candidate fix through the budget service. 409 `stale-fix` when the budget changed since it was shown. */
export function useApplyBudgetFix(eventId: string) {
  const queryClient = useQueryClient()
  const refresh = useRefreshBudget(eventId)
  return useMutation({
    mutationFn: (variables: ApplyFixVariables) =>
      apiRequest<BudgetFixApplyResponse>(`${base(eventId)}/budget-check/fixes`, {
        method: 'POST',
        body: variables,
        headers: idempotencyKeyFor(variables),
      }),
    onSettled: () => {
      refresh()
      void queryClient.invalidateQueries({ queryKey: queryKeys.budgets.all })
      void queryClient.invalidateQueries({ queryKey: queryKeys.events.readiness(eventId) })
    },
  })
}

export function useAiWorkflow(eventId: string, enabled = true) {
  return useQuery({
    queryKey: queryKeys.aiWorkflow(eventId),
    queryFn: ({ signal }) => apiRequest<AiWorkflow>(`${base(eventId)}/ai-workflow/`, { signal }),
    enabled,
    refetchInterval: (query) => (query.state.data?.hasActiveRuns ? POLL_MS : false),
  })
}

/** Starts the given stages side by side; each stage has its own outcome. */
export function useStartStages(eventId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (kinds: string[]) =>
      apiRequest<WorkflowStartResponse>(`${base(eventId)}/ai-workflow/stages`, { method: 'POST', body: { kinds } }),
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: queryKeys.aiWorkflow(eventId) })
      void queryClient.invalidateQueries({ queryKey: ['venue-shortlist', eventId] })
      void queryClient.invalidateQueries({ queryKey: ['resource-proposal', eventId] })
      void queryClient.invalidateQueries({ queryKey: ['budget-check', eventId] })
    },
  })
}

/** Cancels every active run of the event. Holds, allocations and the budget are left as they are. */
export function useCancelWorkflow(eventId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () =>
      apiRequest<WorkflowCancelResponse>(`${base(eventId)}/ai-workflow/cancel`, { method: 'POST', body: {} }),
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: queryKeys.aiWorkflow(eventId) })
      void queryClient.invalidateQueries({ queryKey: ['ai-runs'] })
    },
  })
}

export function useApprovalAssistance(id: string) {
  return useQuery({
    queryKey: queryKeys.approvalAssistance(id),
    queryFn: ({ signal }) =>
      apiRequest<ApprovalAssistance>(`/api/v1/approvals/${encodeURIComponent(id)}/ai-assistance`, { signal }),
    enabled: Boolean(id),
  })
}
