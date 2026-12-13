import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys, type ApprovalsParams } from '@/lib/api/query-keys'
import {
  ifMatch,
  toQuery,
  type ApprovalDetail,
  type ApprovalPolicy,
  type ApprovalPolicyInput,
  type ApprovalSummaryPage,
  type DecisionInput,
  type DecisionResult,
  type ScheduleResult,
  type Submission,
} from '@/lib/api/types'

const APPROVALS = '/api/v1/approvals'
const POLICIES = '/api/v1/approval-policies'
const eventPath = (eventId: string) => `/api/v1/events/${eventId}`

/** What an event status change moves: the event, its history and the organizer's list. */
function invalidateEvent(queryClient: QueryClient, eventId: string) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: queryKeys.events.detail(eventId) }),
    queryClient.invalidateQueries({ queryKey: queryKeys.events.history(eventId) }),
    queryClient.invalidateQueries({ queryKey: queryKeys.events.mineAll }),
  ])
}

// ---- Organizer: submit and schedule (events.update_own / events.update_any) ---------------------------------

/**
 * Draft or ChangesRequested → UnderReview. Answers the new request, the Warning rule results and the venue and
 * equipment holds extended to cover the review. Errors to expect: `not-ready-for-approval` (with `problems` and
 * `ruleFailures`), `no-approval-policy`, `invalid-transition` (wrong status).
 */
export function useSubmitForApproval() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ eventId }: { eventId: string }) =>
      apiRequest<Submission>(`${eventPath(eventId)}/submit-for-approval`, { method: 'POST' }),
    onSuccess: (_submission, { eventId }) =>
      Promise.all([
        invalidateEvent(queryClient, eventId),
        queryClient.invalidateQueries({ queryKey: queryKeys.approvals.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.budgets.detail(eventId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.reservations.forEvent(eventId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.allocations.forEvent(eventId) }),
      ]),
  })
}

/**
 * Approved → Scheduled in one transaction (locks the budget). Errors to expect: `not-ready-to-schedule` (with
 * `pendingConfirmations`, `problems`, `ruleFailures`) and `invalid-state` (including a second call).
 */
export function useScheduleEvent() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ eventId }: { eventId: string }) =>
      apiRequest<ScheduleResult>(`${eventPath(eventId)}/schedule`, { method: 'POST' }),
    onSuccess: (_result, { eventId }) =>
      Promise.all([
        invalidateEvent(queryClient, eventId),
        queryClient.invalidateQueries({ queryKey: queryKeys.publicEvents.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.budgets.detail(eventId) }),
      ]),
  })
}

// ---- Approver inbox (approvals.decide_assigned / approvals.override) --------------------------------------------

/** Requests the caller may decide (never their own events); `mine: false` with approvals.override shows all. */
export function useApprovals(params: ApprovalsParams = {}) {
  return useQuery({
    queryKey: queryKeys.approvals.list(params),
    queryFn: ({ signal }) => apiRequest<ApprovalSummaryPage>(`${APPROVALS}${toQuery({ ...params })}`, { signal }),
  })
}

/** A request with its decisions, the event, a budget summary, the venue reservation and equipment allocations. */
export function useApproval(id: string | undefined) {
  return useQuery({
    queryKey: queryKeys.approvals.detail(id ?? ''),
    queryFn: ({ signal }) => apiRequest<ApprovalDetail>(`${APPROVALS}/${id ?? ''}`, { signal }),
    enabled: Boolean(id),
  })
}

/**
 * Approve, Reject or RequestChanges (a comment is required for the last two and for an override). Errors to expect:
 * `self-approval` (403), `already-decided`, `approval-closed`.
 */
export function useDecideApproval() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, input }: { id: string; input: DecisionInput }) =>
      apiRequest<DecisionResult>(`${APPROVALS}/${id}/decisions`, {
        method: 'POST',
        body: { decision: input.decision, comment: input.comment ?? null, override: input.override ?? false },
      }),
    onSuccess: (result) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.approvals.all }),
        invalidateEvent(queryClient, result.request.eventId),
      ]),
  })
}

// ---- Approval policies (approval_policies.manage) ---------------------------------------------------------------

export function useApprovalPolicies() {
  return useQuery({
    queryKey: queryKeys.approvalPolicies,
    queryFn: ({ signal }) => apiRequest<ApprovalPolicy[]>(POLICIES, { signal }),
  })
}

function usePolicyMutation<TVariables>(mutationFn: (variables: TVariables) => Promise<ApprovalPolicy>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: queryKeys.approvalPolicies }),
  })
}

/** Errors to expect: `invalid-condition` (422 with `errors`), 400 for an unknown role. */
export function useCreateApprovalPolicy() {
  return usePolicyMutation((input: ApprovalPolicyInput) =>
    apiRequest<ApprovalPolicy>(POLICIES, { method: 'POST', body: input }),
  )
}

/** Policies are deactivated (isActive false), never deleted. If-Match is optional. */
export function useUpdateApprovalPolicy() {
  return usePolicyMutation(({ id, input, version }: { id: string; input: ApprovalPolicyInput; version?: string }) =>
    apiRequest<ApprovalPolicy>(`${POLICIES}/${id}`, {
      method: 'PUT',
      body: input,
      headers: version ? ifMatch(version) : undefined,
    }),
  )
}
