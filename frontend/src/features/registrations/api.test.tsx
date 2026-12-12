import { act, renderHook, waitFor } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it, vi } from 'vitest'
import { useAttendees, useCancelRegistration, useJoinWaitlist, useRegister } from '@/features/registrations/api'
import { ApiError } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import { useAuthStore } from '@/stores/auth-store'
import { registrationFixture } from '@/test/api-fixtures'
import { problem } from '@/test/auth-fixtures'
import { API, server } from '@/test/msw-server'
import { createQueryWrapper } from '@/test/query-wrapper'

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/

function signIn() {
  useAuthStore.getState().setSession('access-1', '2030-01-01T00:00:00Z')
}

describe('registration hooks', () => {
  it('sends an Idempotency-Key, reuses it when the same call is retried and uses a new one per call', async () => {
    signIn()
    const keys: (string | null)[] = []
    let calls = 0
    server.use(
      http.post(`${API}/api/v1/events/e1/registrations`, ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key'))
        calls += 1
        // The first attempt fails like a dropped gateway; the retry succeeds.
        return calls === 1
          ? problem(503, 'Unavailable', 'internal')
          : HttpResponse.json(registrationFixture(), { status: 201 })
      }),
    )
    const { wrapper } = createQueryWrapper({ mutationRetry: 1 })
    const { result } = renderHook(() => useRegister(), { wrapper })

    await act(() => result.current.mutateAsync({ eventId: 'e1', ticketTypeId: 't1' }))
    await act(() => result.current.mutateAsync({ eventId: 'e1', ticketTypeId: 't1' }))

    expect(keys).toHaveLength(3)
    expect(keys[0]).toMatch(UUID)
    expect(keys[1]).toBe(keys[0])
    expect(keys[2]).not.toBe(keys[0])
  })

  it('invalidates my lists, the public listing and the attendee list after registering', async () => {
    signIn()
    server.use(
      http.post(`${API}/api/v1/events/e1/registrations`, () =>
        HttpResponse.json(registrationFixture(), { status: 201 }),
      ),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useRegister(), { wrapper })

    await act(() => result.current.mutateAsync({ eventId: 'e1', ticketTypeId: 't1' }))

    const keys = invalidate.mock.calls.map(([filters]) => filters?.queryKey)
    expect(keys).toEqual(
      expect.arrayContaining([queryKeys.me.all, queryKeys.publicEvents.all, queryKeys.events.attendeesAll('e1')]),
    )
  })

  it('reports sold-out with its problem type so the UI can offer the waitlist', async () => {
    signIn()
    server.use(http.post(`${API}/api/v1/events/e1/registrations`, () => problem(409, 'Sold out.', 'sold-out')))
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useRegister(), { wrapper })

    const error = await result.current.mutateAsync({ eventId: 'e1', ticketTypeId: 't1' }).catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).is('sold-out')).toBe(true)
  })

  it('joins the waitlist with its own key and cancels registrations with DELETE', async () => {
    signIn()
    let waitlistKey: string | null = null
    let deleted = false
    server.use(
      http.post(`${API}/api/v1/events/e1/waitlist`, ({ request }) => {
        waitlistKey = request.headers.get('Idempotency-Key')
        return HttpResponse.json({}, { status: 201 })
      }),
      http.delete(`${API}/api/v1/registrations/r1`, () => {
        deleted = true
        return new HttpResponse(null, { status: 204 })
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const join = renderHook(() => useJoinWaitlist(), { wrapper })
    const cancel = renderHook(() => useCancelRegistration(), { wrapper })

    await act(() => join.result.current.mutateAsync({ eventId: 'e1', ticketTypeId: 't1' }))
    await act(() => cancel.result.current.mutateAsync({ registrationId: 'r1', eventId: 'e1' }))

    expect(waitlistKey).toMatch(UUID)
    expect(deleted).toBe(true)
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.me.waitlistAll })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.events.attendeesAll('e1') })
  })

  it('searches attendees by name or e-mail and status', async () => {
    signIn()
    let url: URL | undefined
    server.use(
      http.get(`${API}/api/v1/events/e1/attendees`, ({ request }) => {
        url = new URL(request.url)
        return HttpResponse.json({ items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 })
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useAttendees('e1', { q: 'ann', status: 'Registered' }), { wrapper })

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(url?.searchParams.get('q')).toBe('ann')
    expect(url?.searchParams.get('status')).toBe('Registered')
  })
})
