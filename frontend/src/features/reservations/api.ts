import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys, type ReservationsParams } from '@/lib/api/query-keys'
import {
  idempotencyKeyFor,
  toQuery,
  type Reservation,
  type ReservationCalendarPage,
  type ReservationRequest,
} from '@/lib/api/types'

/** Reservations of one event (the organizer, or anyone with `events.read_any` / `reservations.read_any`). */
export function useEventReservations(eventId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.reservations.forEvent(eventId ?? ''),
    queryFn: ({ signal }) => apiRequest<Reservation[]>(`/api/v1/events/${eventId ?? ''}/reservations`, { signal }),
    enabled: Boolean(eventId),
  })
}

/** The reservation calendar (`reservations.read_any`). A venue manager sees only the venues they manage. */
export function useReservations(params: ReservationsParams = {}) {
  return useQuery({
    queryKey: queryKeys.reservations.list(params),
    queryFn: ({ signal }) =>
      apiRequest<ReservationCalendarPage>(`/api/v1/reservations${toQuery({ ...params })}`, { signal }),
  })
}

function refreshReservation(queryClient: QueryClient, reservation: Reservation) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: queryKeys.reservations.forEvent(reservation.eventId) }),
    queryClient.invalidateQueries({ queryKey: queryKeys.reservations.all }),
    queryClient.invalidateQueries({ queryKey: queryKeys.venues.availabilityAll(reservation.venueId) }),
    queryClient.invalidateQueries({ queryKey: queryKeys.venues.searchAll }),
  ])
}

export interface HoldVariables extends ReservationRequest {
  eventId: string
}

/**
 * Places a hold on a venue for an event. Every call carries its own Idempotency-Key (retries reuse it), so a
 * retried request never holds twice. Errors to expect (`ApiError.is(...)`): `venue-conflict` and `venue-blocked`
 * (the problem's `conflict` has the clashing window), `reservation-exists`, `capacity-too-small`,
 * `venue-inactive`, `event-not-reservable`, `window-does-not-cover-event`.
 */
export function useHoldVenue() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (variables: HoldVariables) =>
      apiRequest<Reservation>(`/api/v1/events/${variables.eventId}/reservations`, {
        method: 'POST',
        body: { venueId: variables.venueId, from: variables.from, to: variables.to },
        headers: idempotencyKeyFor(variables),
      }),
    onSuccess: (reservation) => refreshReservation(queryClient, reservation),
  })
}

/** Confirms a hold (the venue's manager or an administrator). Errors: `hold-expired`, `invalid-state`. */
export function useConfirmReservation() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id }: { id: string }) =>
      apiRequest<Reservation>(`/api/v1/reservations/${id}/confirm`, { method: 'POST' }),
    onSuccess: (reservation) => refreshReservation(queryClient, reservation),
  })
}

/** Releases a held or confirmed reservation (the organizer or the venue's manager). Errors: `invalid-state`. */
export function useReleaseReservation() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, reason }: { id: string; reason?: string }) =>
      apiRequest<Reservation>(`/api/v1/reservations/${id}/release`, {
        method: 'POST',
        body: { reason: reason ?? null },
      }),
    onSuccess: (reservation) => refreshReservation(queryClient, reservation),
  })
}

/** Moves a hold's expiry (the venue's manager). Errors: `hold-extension-limit`, `hold-expired`, `invalid-state`. */
export function useExtendHold() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, holdExpiresAt }: { id: string; holdExpiresAt: string }) =>
      apiRequest<Reservation>(`/api/v1/reservations/${id}/extend-hold`, { method: 'POST', body: { holdExpiresAt } }),
    onSuccess: (reservation) => refreshReservation(queryClient, reservation),
  })
}
