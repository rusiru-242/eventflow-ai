import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys, type MyEventsParams, type PublicEventsParams } from '@/lib/api/query-keys'
import {
  ifMatch,
  toQuery,
  type EventCategory,
  type EventHistoryEntry,
  type EventInput,
  type EventResponse,
  type EventStatus,
  type EventSummaryPage,
  type PublicEvent,
  type PublicEventSummaryPage,
  type TicketType,
  type TicketTypeInput,
} from '@/lib/api/types'

const EVENTS = '/api/v1/events'

// ---- Queries -------------------------------------------------------------------------------------------------

export function useEventCategories() {
  return useQuery({
    queryKey: queryKeys.categories,
    queryFn: ({ signal }) => apiRequest<EventCategory[]>('/api/v1/event-categories', { signal, anonymous: true }),
    staleTime: 10 * 60_000,
  })
}

export function useMyEvents(params: MyEventsParams = {}) {
  return useQuery({
    queryKey: queryKeys.events.mine(params),
    queryFn: ({ signal }) => apiRequest<EventSummaryPage>(`${EVENTS}/mine${toQuery({ ...params })}`, { signal }),
  })
}

export function useEvent(id: string | undefined) {
  return useQuery({
    queryKey: queryKeys.events.detail(id ?? ''),
    queryFn: ({ signal }) => apiRequest<EventResponse>(`${EVENTS}/${id ?? ''}`, { signal }),
    enabled: Boolean(id),
  })
}

export function useEventHistory(id: string | undefined) {
  return useQuery({
    queryKey: queryKeys.events.history(id ?? ''),
    queryFn: ({ signal }) => apiRequest<EventHistoryEntry[]>(`${EVENTS}/${id ?? ''}/history`, { signal }),
    enabled: Boolean(id),
  })
}

export function useTicketTypes(eventId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.events.ticketTypes(eventId ?? ''),
    queryFn: ({ signal }) => apiRequest<TicketType[]>(`${EVENTS}/${eventId ?? ''}/ticket-types`, { signal }),
    enabled: Boolean(eventId),
  })
}

/** Published, public events (anonymous). */
export function usePublicEvents(params: PublicEventsParams = {}) {
  return useQuery({
    queryKey: queryKeys.publicEvents.list(params),
    queryFn: ({ signal }) =>
      apiRequest<PublicEventSummaryPage>(`${EVENTS}/public${toQuery({ ...params })}`, { signal, anonymous: true }),
  })
}

/** A published event by slug, with its ticket types and seats left (anonymous). */
export function usePublicEvent(slug: string | undefined) {
  return useQuery({
    queryKey: queryKeys.publicEvents.detail(slug ?? ''),
    queryFn: ({ signal }) =>
      apiRequest<PublicEvent>(`${EVENTS}/public/${encodeURIComponent(slug ?? '')}`, { signal, anonymous: true }),
    enabled: Boolean(slug),
  })
}

// ---- Mutations -----------------------------------------------------------------------------------------------

export function useCreateEvent() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (input: EventInput) => apiRequest<EventResponse>(EVENTS, { method: 'POST', body: input }),
    onSuccess: (created) => {
      queryClient.setQueryData(queryKeys.events.detail(created.id), created)
      return queryClient.invalidateQueries({ queryKey: queryKeys.events.mineAll })
    },
  })
}

export interface UpdateEventVariables {
  id: string
  /** `version` of the event as last read: a stale version fails with 412 (`precondition-failed`). */
  version: string
  input: EventInput
}

export function useUpdateEvent() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, version, input }: UpdateEventVariables) =>
      apiRequest<EventResponse>(`${EVENTS}/${id}`, { method: 'PUT', body: input, headers: ifMatch(version) }),
    onSuccess: (updated) => {
      queryClient.setQueryData(queryKeys.events.detail(updated.id), updated)
      return Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.events.mineAll }),
        queryClient.invalidateQueries({ queryKey: queryKeys.publicEvents.all }),
      ])
    },
  })
}

export function useDeleteEvent() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, version }: { id: string; version?: string }) =>
      apiRequest<undefined>(`${EVENTS}/${id}`, { method: 'DELETE', headers: version ? ifMatch(version) : undefined }),
    onSuccess: (_, { id }) => {
      queryClient.removeQueries({ queryKey: queryKeys.events.detail(id) })
      return queryClient.invalidateQueries({ queryKey: queryKeys.events.mineAll })
    },
  })
}

export interface TransitionVariables {
  id: string
  to: EventStatus
  reason?: string
  /** Optional: when given, the transition fails with 412 if the event changed since it was read. */
  version?: string
}

/** Publish, cancel or complete an event. Cancelling also cancels its registrations, so attendee lists refresh. */
export function useTransitionEvent() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, to, reason, version }: TransitionVariables) =>
      apiRequest<EventResponse>(`${EVENTS}/${id}/transitions`, {
        method: 'POST',
        body: { to, reason: reason ?? null },
        headers: version ? ifMatch(version) : undefined,
      }),
    onSuccess: (updated) => {
      queryClient.setQueryData(queryKeys.events.detail(updated.id), updated)
      return Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.events.history(updated.id) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.events.mineAll }),
        queryClient.invalidateQueries({ queryKey: queryKeys.events.attendeesAll(updated.id) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.publicEvents.all }),
      ])
    },
  })
}

function useTicketTypeMutation<TVariables extends { eventId: string }, TResult>(
  mutationFn: (variables: TVariables) => Promise<TResult>,
) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: (_, { eventId }) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.events.ticketTypes(eventId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.publicEvents.all }),
      ]),
  })
}

export function useCreateTicketType() {
  return useTicketTypeMutation(({ eventId, input }: { eventId: string; input: TicketTypeInput }) =>
    apiRequest<TicketType>(`${EVENTS}/${eventId}/ticket-types`, { method: 'POST', body: input }),
  )
}

export function useUpdateTicketType() {
  return useTicketTypeMutation(
    ({ eventId, id, version, input }: { eventId: string; id: string; version: string; input: TicketTypeInput }) =>
      apiRequest<TicketType>(`${EVENTS}/${eventId}/ticket-types/${id}`, {
        method: 'PUT',
        body: input,
        headers: ifMatch(version),
      }),
  )
}

export function useDeleteTicketType() {
  return useTicketTypeMutation(({ eventId, id }: { eventId: string; id: string }) =>
    apiRequest<undefined>(`${EVENTS}/${eventId}/ticket-types/${id}`, { method: 'DELETE' }),
  )
}
