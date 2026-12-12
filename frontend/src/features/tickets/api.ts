import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ApiError, apiRequest } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import type { CheckInRequest, CheckInResult, TicketQr } from '@/lib/api/types'

/**
 * The signed QR payload of one of the user's tickets, to render as a QR code on the device (the API stores no
 * image). Not retried on 4xx: 404 is someone else's ticket and 409 (`ticket-not-valid`) a cancelled one.
 */
export function useTicketQr(ticketId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.tickets.qr(ticketId ?? ''),
    queryFn: ({ signal }) => apiRequest<TicketQr>(`/api/v1/tickets/${ticketId ?? ''}/qr`, { signal }),
    enabled: Boolean(ticketId),
    staleTime: 5 * 60_000,
    retry: (failureCount, error) => !(error instanceof ApiError && (error.status ?? 0) < 500) && failureCount < 2,
  })
}

/**
 * Checks a scanned ticket in. Each scan is a separate attempt (no automatic retry): a duplicate is reported as
 * 409 `duplicate-check-in`, a forged or foreign code as 422 `invalid-ticket` / `wrong-event`.
 */
export function useCheckIn() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (request: CheckInRequest) =>
      apiRequest<CheckInResult>('/api/v1/checkins/scan', { method: 'POST', body: request }),
    onSuccess: (_, { eventId }) => queryClient.invalidateQueries({ queryKey: queryKeys.events.attendeesAll(eventId) }),
  })
}
