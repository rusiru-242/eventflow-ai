import { act, renderHook, waitFor } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it, vi } from 'vitest'
import {
  useConfirmReservation,
  useEventReservations,
  useHoldVenue,
  useReleaseReservation,
  useReservations,
} from '@/features/reservations/api'
import { ApiError } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import { useAuthStore } from '@/stores/auth-store'
import { reservationFixture } from '@/test/api-fixtures'
import { problem } from '@/test/auth-fixtures'
import { API, server } from '@/test/msw-server'
import { createQueryWrapper } from '@/test/query-wrapper'

function signIn() {
  useAuthStore.getState().setSession('access-1', '2030-01-01T00:00:00Z')
}

const slot = { venueId: 'v1', from: '2027-03-01T12:00:00Z', to: '2027-03-01T18:00:00Z' }

describe('reservation hooks', () => {
  it('holds a venue with an Idempotency-Key that a retry of the same call reuses', async () => {
    signIn()
    const keys: (string | null)[] = []
    let body: unknown
    server.use(
      http.post(`${API}/api/v1/events/e1/reservations`, async ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key'))
        body = await request.json()
        return keys.length === 1
          ? problem(503, 'Unavailable', 'internal')
          : HttpResponse.json(reservationFixture(), { status: 201 })
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper({ mutationRetry: 1 })
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useHoldVenue(), { wrapper })

    const held = await act(() => result.current.mutateAsync({ eventId: 'e1', ...slot }))

    expect(held.status).toBe('Held')
    expect(keys).toHaveLength(2)
    expect(keys[0]).toBeTruthy()
    expect(keys[1]).toBe(keys[0])
    expect(body).toEqual(slot)
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.reservations.forEvent('e1') })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.venues.availabilityAll('v1') })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.venues.searchAll })
  })

  it('reports a double booking as venue-conflict', async () => {
    signIn()
    server.use(
      http.post(`${API}/api/v1/events/e1/reservations`, () =>
        problem(409, 'The venue is already reserved for part of this window.', 'venue-conflict'),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useHoldVenue(), { wrapper })

    const error = await result.current.mutateAsync({ eventId: 'e1', ...slot }).catch((e: unknown) => e)

    expect((error as ApiError).is('venue-conflict')).toBe(true)
  })

  it('lists the reservations of an event and the calendar with filters', async () => {
    signIn()
    let url: URL | undefined
    server.use(
      http.get(`${API}/api/v1/events/e1/reservations`, () => HttpResponse.json([reservationFixture()])),
      http.get(`${API}/api/v1/reservations`, ({ request }) => {
        url = new URL(request.url)
        return HttpResponse.json({ items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 })
      }),
    )
    const { wrapper } = createQueryWrapper()
    const forEvent = renderHook(() => useEventReservations('e1'), { wrapper })
    const calendar = renderHook(() => useReservations({ venueId: 'v1', status: 'Confirmed' }), { wrapper })

    await waitFor(() => {
      expect(forEvent.result.current.data).toHaveLength(1)
      expect(calendar.result.current.isSuccess).toBe(true)
    })
    expect(url?.searchParams.get('venueId')).toBe('v1')
    expect(url?.searchParams.get('status')).toBe('Confirmed')
  })

  it('confirms a hold, and an expired hold reports hold-expired', async () => {
    signIn()
    let calls = 0
    server.use(
      http.post(`${API}/api/v1/reservations/res1/confirm`, () => {
        calls += 1
        return calls === 1
          ? HttpResponse.json(reservationFixture({ status: 'Confirmed', holdExpiresAt: null }))
          : problem(409, 'The hold has expired.', 'hold-expired')
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useConfirmReservation(), { wrapper })

    const confirmed = await act(() => result.current.mutateAsync({ id: 'res1' }))
    const error = await result.current.mutateAsync({ id: 'res1' }).catch((e: unknown) => e)

    expect(confirmed.status).toBe('Confirmed')
    expect((error as ApiError).is('hold-expired')).toBe(true)
  })

  it('releases with an optional reason', async () => {
    signIn()
    const bodies: unknown[] = []
    server.use(
      http.post(`${API}/api/v1/reservations/res1/release`, async ({ request }) => {
        bodies.push(await request.json())
        return HttpResponse.json(reservationFixture({ status: 'Released', holdExpiresAt: null }))
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useReleaseReservation(), { wrapper })

    await act(() => result.current.mutateAsync({ id: 'res1', reason: 'Moved to another hall' }))
    await act(() => result.current.mutateAsync({ id: 'res1' }))

    expect(bodies).toEqual([{ reason: 'Moved to another hall' }, { reason: null }])
  })
})
