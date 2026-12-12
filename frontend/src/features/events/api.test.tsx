import { act, renderHook, waitFor } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it, vi } from 'vitest'
import {
  useCreateTicketType,
  useMyEvents,
  usePublicEvent,
  useTransitionEvent,
  useUpdateEvent,
} from '@/features/events/api'
import { ApiError } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import { useAuthStore } from '@/stores/auth-store'
import { eventFixture, ticketTypeFixture } from '@/test/api-fixtures'
import { problem } from '@/test/auth-fixtures'
import { API, server } from '@/test/msw-server'
import { createQueryWrapper } from '@/test/query-wrapper'

function signIn() {
  useAuthStore.getState().setSession('access-1', '2030-01-01T00:00:00Z')
}

describe('event hooks', () => {
  it('lists my events with paging, filter and sort in the query string', async () => {
    signIn()
    let url: URL | undefined
    server.use(
      http.get(`${API}/api/v1/events/mine`, ({ request }) => {
        url = new URL(request.url)
        return HttpResponse.json({ items: [], page: 2, pageSize: 5, totalCount: 6, totalPages: 2 })
      }),
    )
    const { wrapper } = createQueryWrapper()

    const { result } = renderHook(() => useMyEvents({ page: 2, pageSize: 5, status: 'Draft', sort: 'title:asc' }), {
      wrapper,
    })

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(result.current.data?.totalPages).toBe(2)
    expect(Object.fromEntries(url?.searchParams ?? [])).toEqual({
      page: '2',
      pageSize: '5',
      status: 'Draft',
      sort: 'title:asc',
    })
  })

  it('updates with If-Match, stores the new event and refreshes the lists', async () => {
    signIn()
    let ifMatch: string | null = null
    const updated = eventFixture({ title: 'Renamed', version: '42' })
    server.use(
      http.put(`${API}/api/v1/events/e1`, ({ request }) => {
        ifMatch = request.headers.get('If-Match')
        return HttpResponse.json(updated, { headers: { ETag: '"42"' } })
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useUpdateEvent(), { wrapper })

    await act(() => result.current.mutateAsync({ id: 'e1', version: '41', input: eventInput() }))

    expect(ifMatch).toBe('"41"')
    expect(queryClient.getQueryData(queryKeys.events.detail('e1'))).toEqual(updated)
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.events.mineAll })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.publicEvents.all })
  })

  it('surfaces a stale version as a precondition-failed ApiError', async () => {
    signIn()
    server.use(
      http.put(`${API}/api/v1/events/e1`, () => problem(412, 'Changed by someone else.', 'precondition-failed')),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useUpdateEvent(), { wrapper })

    const error = await result.current
      .mutateAsync({ id: 'e1', version: '1', input: eventInput() })
      .catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).status).toBe(412)
    expect((error as ApiError).is('precondition-failed')).toBe(true)
  })

  it('posts a transition and invalidates history, attendees and the public listing', async () => {
    signIn()
    let body: unknown
    server.use(
      http.post(`${API}/api/v1/events/e1/transitions`, async ({ request }) => {
        body = await request.json()
        return HttpResponse.json(eventFixture({ status: 'Cancelled', availableTransitions: [] }))
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useTransitionEvent(), { wrapper })

    await act(() => result.current.mutateAsync({ id: 'e1', to: 'Cancelled', reason: 'Venue flooded' }))

    expect(body).toEqual({ to: 'Cancelled', reason: 'Venue flooded' })
    const keys = invalidate.mock.calls.map(([filters]) => filters?.queryKey)
    expect(keys).toEqual(
      expect.arrayContaining([
        queryKeys.events.history('e1'),
        queryKeys.events.attendeesAll('e1'),
        queryKeys.events.mineAll,
        queryKeys.publicEvents.all,
      ]),
    )
  })

  it('reports invalid transitions with their problem type', async () => {
    signIn()
    server.use(
      http.post(`${API}/api/v1/events/e1/transitions`, () =>
        problem(409, 'An event cannot move from Draft to Published.', 'invalid-transition'),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useTransitionEvent(), { wrapper })

    const error = await result.current.mutateAsync({ id: 'e1', to: 'Published' }).catch((e: unknown) => e)

    expect((error as ApiError).is('invalid-transition')).toBe(true)
  })

  it('creates ticket types with string money and refreshes the event ticket types', async () => {
    signIn()
    let body: unknown
    server.use(
      http.post(`${API}/api/v1/events/e1/ticket-types`, async ({ request }) => {
        body = await request.json()
        return HttpResponse.json(ticketTypeFixture(), { status: 201 })
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useCreateTicketType(), { wrapper })

    await act(() =>
      result.current.mutateAsync({
        eventId: 'e1',
        input: {
          name: 'General',
          price: '1500.00',
          currency: null,
          capacity: 10,
          salesStartsAt: null,
          salesEndsAt: null,
        },
      }),
    )

    expect(body).toMatchObject({ price: '1500.00', capacity: 10 })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.events.ticketTypes('e1') })
  })

  it('reads public events anonymously even when signed in', async () => {
    signIn()
    let authorization: string | null = 'unset'
    server.use(
      http.get(`${API}/api/v1/events/public/harbour-jazz-night`, ({ request }) => {
        authorization = request.headers.get('Authorization')
        return HttpResponse.json({
          ...eventFixture(),
          ticketTypes: [],
        })
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => usePublicEvent('harbour-jazz-night'), { wrapper })

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(authorization).toBeNull()
  })
})

function eventInput() {
  return {
    title: 'Renamed',
    description: null,
    categoryId: 'c1',
    timeZone: 'Asia/Colombo',
    expectedAttendance: 100,
    visibility: 'Public' as const,
    startsAt: '2027-03-01T13:30:00Z',
    endsAt: '2027-03-01T17:30:00Z',
  }
}
