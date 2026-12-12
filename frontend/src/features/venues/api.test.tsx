import { act, renderHook, waitFor } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it, vi } from 'vitest'
import {
  useCreateVenueBlock,
  useUpdateVenue,
  useVenueAvailability,
  useVenueFeatures,
  useVenueSearch,
  useVenues,
} from '@/features/venues/api'
import { ApiError } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import type { VenueInput } from '@/lib/api/types'
import { useAuthStore } from '@/stores/auth-store'
import { venueFixture } from '@/test/api-fixtures'
import { problem } from '@/test/auth-fixtures'
import { API, server } from '@/test/msw-server'
import { createQueryWrapper } from '@/test/query-wrapper'

function signIn() {
  useAuthStore.getState().setSession('access-1', '2030-01-01T00:00:00Z')
}

const emptyPage = { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 }

describe('venue hooks', () => {
  it('lists venues with the feature codes joined by commas', async () => {
    signIn()
    let url: URL | undefined
    server.use(
      http.get(`${API}/api/v1/venues`, ({ request }) => {
        url = new URL(request.url)
        return HttpResponse.json(emptyPage)
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(
      () => useVenues({ city: 'Colombo', minCapacity: 100, features: ['projector', 'parking'], page: 2 }),
      { wrapper },
    )

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(url?.searchParams.get('features')).toBe('projector,parking')
    expect(url?.searchParams.get('minCapacity')).toBe('100')
    expect(url?.searchParams.get('city')).toBe('Colombo')
    expect(url?.searchParams.get('page')).toBe('2')
  })

  it('waits for a window before searching, then sends it with the filters', async () => {
    signIn()
    const urls: URL[] = []
    server.use(
      http.get(`${API}/api/v1/venues/search`, ({ request }) => {
        urls.push(new URL(request.url))
        return HttpResponse.json({
          ...emptyPage,
          totalCount: 1,
          totalPages: 1,
          items: [
            {
              venue: {
                id: 'v1',
                name: 'Harbour Hall',
                slug: 'harbour-hall',
                city: 'Colombo',
                country: 'LK',
                capacity: 300,
                hourlyRate: '5000.00',
                dailyRate: null,
                currency: 'LKR',
                timeZone: 'Asia/Colombo',
                isActive: true,
                managerId: null,
                featureCodes: [],
              },
              price: { amount: '30000.00', currency: 'LKR', hours: 6, days: 1, basis: 'Hourly' },
            },
          ],
        })
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result, rerender } = renderHook(
      ({ window }: { window?: { from: string; to: string } }) =>
        useVenueSearch(window ? { ...window, minCapacity: 50 } : undefined),
      { wrapper, initialProps: {} },
    )

    expect(result.current.fetchStatus).toBe('idle')
    rerender({ window: { from: '2027-03-01T12:00:00Z', to: '2027-03-01T18:00:00Z' } })

    await waitFor(() => {
      expect(result.current.data?.items[0]?.price.amount).toBe('30000.00')
    })
    expect(urls).toHaveLength(1)
    expect(urls[0]?.searchParams.get('from')).toBe('2027-03-01T12:00:00Z')
    expect(urls[0]?.searchParams.get('minCapacity')).toBe('50')
    expect(urls[0]?.searchParams.has('features')).toBe(false)
  })

  it('reads availability for a window; a caller who cannot manage the venue gets intervals without details', async () => {
    signIn()
    server.use(
      http.get(`${API}/api/v1/venues/v1/availability`, ({ request }) => {
        const url = new URL(request.url)
        return HttpResponse.json({
          venueId: 'v1',
          from: url.searchParams.get('from'),
          to: url.searchParams.get('to'),
          detailed: false,
          busy: [
            {
              kind: 'Reserved',
              from: '2027-03-01T12:00:00Z',
              to: '2027-03-01T18:00:00Z',
              reason: null,
              reservationId: null,
              reservationStatus: null,
              eventId: null,
              eventTitle: null,
              organizerName: null,
            },
          ],
        })
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useVenueAvailability('v1', '2027-03-01T00:00:00Z', '2027-03-02T00:00:00Z'), {
      wrapper,
    })

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(result.current.data?.detailed).toBe(false)
    expect(result.current.data?.busy[0]?.eventTitle).toBeNull()
    expect(result.current.data?.from).toBe('2027-03-01T00:00:00Z')
  })

  it('updates a venue with If-Match and refreshes the detail, list and search', async () => {
    signIn()
    let ifMatch: string | null = null
    server.use(
      http.put(`${API}/api/v1/venues/v1`, ({ request }) => {
        ifMatch = request.headers.get('If-Match')
        return HttpResponse.json(venueFixture({ name: 'Harbour Hall East', version: '13' }))
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useUpdateVenue(), { wrapper })

    const input: VenueInput = {
      name: 'Harbour Hall East',
      addressLine1: '1 Marine Drive',
      city: 'Colombo',
      country: 'LK',
      capacity: 300,
      hourlyRate: '5000.00',
      dailyRate: '30000.00',
      currency: 'LKR',
      timeZone: 'Asia/Colombo',
      features: [],
    }
    await act(() => result.current.mutateAsync({ id: 'v1', version: '12', input }))

    expect(ifMatch).toBe('"12"')
    expect(queryClient.getQueryData(queryKeys.venues.detail('v1'))).toMatchObject({ version: '13' })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.venues.listAll })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.venues.searchAll })
  })

  it('surfaces a block conflict with the clashing window', async () => {
    signIn()
    server.use(
      http.post(`${API}/api/v1/venues/v1/blocks`, () =>
        HttpResponse.json(
          {
            type: 'urn:eventflow:problems:venue-block-conflict',
            title: 'The block overlaps a reservation.',
            status: 409,
            conflict: { from: '2027-03-01T12:00:00Z', to: '2027-03-01T18:00:00Z' },
          },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useCreateVenueBlock(), { wrapper })

    const error = await result.current
      .mutateAsync({
        venueId: 'v1',
        input: { from: '2027-03-01T00:00:00Z', to: '2027-03-02T00:00:00Z', reason: 'Maintenance' },
      })
      .catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).is('venue-block-conflict')).toBe(true)
  })

  it('reports a missing permission on the feature list as 403', async () => {
    signIn()
    server.use(http.get(`${API}/api/v1/venue-features`, () => problem(403, 'Forbidden', 'forbidden')))
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useVenueFeatures(), { wrapper })

    await waitFor(() => {
      expect(result.current.isError).toBe(true)
    })
    expect((result.current.error as ApiError).status).toBe(403)
  })
})
