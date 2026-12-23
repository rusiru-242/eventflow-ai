import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'
import { apiDownload, apiRequest, ApiError } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import type {
  EventApproval,
  EventRequest,
  OrganizerDashboard,
  PlanningRequestInput,
  PlanningRequestResult,
  Readiness,
} from '@/lib/api/types'

const eventPath = (eventId: string) => `/api/v1/events/${eventId}`

/** The organizer dashboard in one request: counts by status, upcoming events, pending actions, registrations. */
export function useOrganizerDashboard() {
  return useQuery({
    queryKey: queryKeys.organizerDashboard,
    queryFn: ({ signal }) => apiRequest<OrganizerDashboard>('/api/v1/organizer/dashboard', { signal }),
  })
}

/**
 * What the event needs before each next step, from the same checks the commands run (submit, schedule, publish,
 * complete). `actions[].allowed` says whether a button may be enabled; `reasons` says why not.
 */
export function useEventReadiness(eventId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.events.readiness(eventId ?? ''),
    queryFn: ({ signal }) => apiRequest<Readiness>(`${eventPath(eventId ?? '')}/readiness`, { signal }),
    enabled: Boolean(eventId),
  })
}

/**
 * Readiness depends on the venue, equipment, budget, approvals and tickets, so any successful mutation while an
 * event workspace is open refreshes it (and the dashboard's pending actions).
 */
export function useReadinessFollowsMutations(eventId: string | undefined) {
  const queryClient = useQueryClient()
  useEffect(() => {
    if (!eventId) return undefined
    return queryClient.getMutationCache().subscribe((event) => {
      if (event.type === 'updated' && event.action.type === 'success') {
        void queryClient.invalidateQueries({ queryKey: queryKeys.events.readiness(eventId) })
        void queryClient.invalidateQueries({ queryKey: queryKeys.organizerDashboard })
      }
    })
  }, [eventId, queryClient])
}

/** The approval requests of one event with their decisions, newest first. */
export function useEventApprovals(eventId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.eventApprovals(eventId ?? ''),
    queryFn: ({ signal }) => apiRequest<EventApproval[]>(`${eventPath(eventId ?? '')}/approvals`, { signal }),
    enabled: Boolean(eventId),
  })
}

// ---- AI planning requests (ADR 0004) -------------------------------------------------------------------------

/** Saved planning request versions, newest first. */
export function usePlanningRequests(eventId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.events.planningRequests(eventId ?? ''),
    queryFn: ({ signal }) => apiRequest<EventRequest[]>(`${eventPath(eventId ?? '')}/planning-requests`, { signal }),
    enabled: Boolean(eventId),
  })
}

/**
 * Saves a new planning request version. With the AI service configured the answer has `aiStatus: "queued"` and a run
 * starts; otherwise it is `not-enabled` and the request is only stored. Errors to expect: `invalid-state` (the
 * event is past planning), `currency-not-allowed`, 400 with field errors.
 */
export function useSavePlanningRequest() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ eventId, input }: { eventId: string; input: PlanningRequestInput }) =>
      apiRequest<PlanningRequestResult>(`${eventPath(eventId)}/planning-requests`, { method: 'POST', body: input }),
    onSuccess: (_result, { eventId }) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.events.planningRequests(eventId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.aiRuns.all }),
      ]),
  })
}

/** Automatic execution of a proposal is not available by design: that endpoint answers 501 with this problem type. */
export function isAiNotEnabled(error: unknown): boolean {
  return error instanceof ApiError && error.is('ai-not-enabled')
}

// ---- Attendee export -----------------------------------------------------------------------------------------

/**
 * Downloads the attendee list as CSV (e-mail addresses only for `attendees.read_any`). The API rate-limits exports
 * and audits each one.
 */
export async function downloadAttendeeExport(eventId: string): Promise<string> {
  const file = await apiDownload(`${eventPath(eventId)}/attendees/export`, {
    headers: { Accept: 'text/csv, application/problem+json' },
  })
  const name = file.fileName ?? 'attendees.csv'
  const url = URL.createObjectURL(file.blob)
  try {
    const link = document.createElement('a')
    link.href = url
    link.download = name
    document.body.append(link)
    link.click()
    link.remove()
  } finally {
    URL.revokeObjectURL(url)
  }
  return name
}
