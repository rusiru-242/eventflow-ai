import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys, type AttendeesParams } from '@/lib/api/query-keys'
import {
  idempotencyKeyFor,
  toQuery,
  type AttendeePage,
  type PageParams,
  type Registration,
  type RegistrationPage,
  type Ticket,
  type TicketPage,
  type WaitlistEntry,
  type WaitlistPage,
} from '@/lib/api/types'

export interface SeatVariables {
  eventId: string
  ticketTypeId: string
}

/**
 * Registers the signed-in user. Every call carries its own Idempotency-Key (retries of the same call reuse it), so
 * a retried request never registers twice. Errors to expect (`ApiError.is(...)`): `already-registered`,
 * `sold-out` (offer the waitlist), `sales-closed`, `own-event`, `registration-closed`.
 */
export function useRegister() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (variables: SeatVariables) =>
      apiRequest<Registration>(`/api/v1/events/${variables.eventId}/registrations`, {
        method: 'POST',
        body: { ticketTypeId: variables.ticketTypeId },
        headers: idempotencyKeyFor(variables),
      }),
    onSuccess: (_, { eventId }) => invalidateAttendance(queryClient, eventId),
  })
}

/** Cancels the user's registration; the seat goes to the next person on the waitlist. */
export function useCancelRegistration() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ registrationId }: { registrationId: string; eventId: string }) =>
      apiRequest<undefined>(`/api/v1/registrations/${registrationId}`, { method: 'DELETE' }),
    onSuccess: (_, { eventId }) => invalidateAttendance(queryClient, eventId),
  })
}

/** Joins the waitlist of a sold-out ticket type (Idempotency-Key per call, as for registering). */
export function useJoinWaitlist() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (variables: SeatVariables) =>
      apiRequest<WaitlistEntry>(`/api/v1/events/${variables.eventId}/waitlist`, {
        method: 'POST',
        body: { ticketTypeId: variables.ticketTypeId },
        headers: idempotencyKeyFor(variables),
      }),
    onSuccess: () => invalidateWaitlist(queryClient),
  })
}

export function useLeaveWaitlist() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ entryId }: { entryId: string }) =>
      apiRequest<undefined>(`/api/v1/waitlist/${entryId}`, { method: 'DELETE' }),
    onSuccess: () => invalidateWaitlist(queryClient),
  })
}

export function useMyRegistrations(params: PageParams = {}) {
  return useQuery({
    queryKey: queryKeys.me.registrations(params),
    queryFn: ({ signal }) =>
      apiRequest<RegistrationPage>(`/api/v1/me/registrations${toQuery({ ...params })}`, { signal }),
  })
}

export function useMyTickets(params: PageParams = {}) {
  return useQuery({
    queryKey: queryKeys.me.tickets(params),
    queryFn: ({ signal }) => apiRequest<TicketPage>(`/api/v1/me/tickets${toQuery({ ...params })}`, { signal }),
  })
}

/** One of the caller's tickets with its event (404 for anyone else's). */
export function useMyTicket(ticketId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.me.ticket(ticketId ?? ''),
    queryFn: ({ signal }) => apiRequest<Ticket>(`/api/v1/me/tickets/${ticketId ?? ''}`, { signal }),
    enabled: Boolean(ticketId),
  })
}

export function useMyWaitlist(params: PageParams = {}) {
  return useQuery({
    queryKey: queryKeys.me.waitlist(params),
    queryFn: ({ signal }) => apiRequest<WaitlistPage>(`/api/v1/me/waitlist${toQuery({ ...params })}`, { signal }),
  })
}

/** The attendee list of an event (its organizer, or attendees.read_any). */
export function useAttendees(eventId: string | undefined, params: AttendeesParams = {}) {
  return useQuery({
    queryKey: queryKeys.events.attendees(eventId ?? '', params),
    queryFn: ({ signal }) =>
      apiRequest<AttendeePage>(`/api/v1/events/${eventId ?? ''}/attendees${toQuery({ ...params })}`, { signal }),
    enabled: Boolean(eventId),
  })
}

type Client = ReturnType<typeof useQueryClient>

function invalidateAttendance(queryClient: Client, eventId: string) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: queryKeys.me.all }),
    queryClient.invalidateQueries({ queryKey: queryKeys.publicEvents.all }),
    queryClient.invalidateQueries({ queryKey: queryKeys.events.attendeesAll(eventId) }),
  ])
}

function invalidateWaitlist(queryClient: Client) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: queryKeys.me.waitlistAll }),
    queryClient.invalidateQueries({ queryKey: queryKeys.publicEvents.all }),
  ])
}
