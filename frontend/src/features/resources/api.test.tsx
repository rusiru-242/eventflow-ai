import { act, renderHook, waitFor } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it, vi } from 'vitest'
import {
  availabilityItems,
  useAdjustStock,
  useAllocateEquipment,
  useAllocationMovements,
  useBatchAvailability,
  useConfirmAllocation,
  useEquipmentAvailability,
  useEquipmentCategories,
  useEquipmentList,
  useRecordMovement,
  useReleaseAllocation,
  useShortages,
  useUpdateEquipment,
} from '@/features/resources/api'
import { ApiError } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import type { EquipmentInput } from '@/lib/api/types'
import { useAuthStore } from '@/stores/auth-store'
import { allocationFixture, equipmentFixture } from '@/test/api-fixtures'
import { problem } from '@/test/auth-fixtures'
import { API, server } from '@/test/msw-server'
import { createQueryWrapper } from '@/test/query-wrapper'

function signIn() {
  useAuthStore.getState().setSession('access-1', '2030-01-01T00:00:00Z')
}

const emptyPage = { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 }
const window_ = { from: '2027-03-01T12:00:00Z', to: '2027-03-01T18:00:00Z' }

describe('equipment hooks', () => {
  it('lists equipment with filters and sort', async () => {
    signIn()
    let url: URL | undefined
    server.use(
      http.get(`${API}/api/v1/equipment`, ({ request }) => {
        url = new URL(request.url)
        return HttpResponse.json(emptyPage)
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(
      () => useEquipmentList({ category: 'c1', q: 'mic', serialized: false, sort: 'dailyRate:desc', page: 2 }),
      { wrapper },
    )

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(url?.searchParams.get('category')).toBe('c1')
    expect(url?.searchParams.get('q')).toBe('mic')
    expect(url?.searchParams.get('serialized')).toBe('false')
    expect(url?.searchParams.get('sort')).toBe('dailyRate:desc')
    expect(url?.searchParams.has('active')).toBe(false)
  })

  it('reads one item availability with the quantity; organizers get it without allocation details', async () => {
    signIn()
    let url: URL | undefined
    server.use(
      http.get(`${API}/api/v1/equipment/q1/availability`, ({ request }) => {
        url = new URL(request.url)
        return HttpResponse.json({
          equipmentId: 'q1',
          ...window_,
          capacity: 10,
          peakDemand: 6,
          available: 4,
          requested: 4,
          fits: true,
          detailed: false,
          segments: [{ from: window_.from, to: window_.to, quantity: 6 }],
          allocations: [
            { ...window_, quantity: 6, status: 'Confirmed', allocationId: null, eventId: null, eventTitle: null },
          ],
        })
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useEquipmentAvailability('q1', window_.from, window_.to, 4), { wrapper })

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(url?.searchParams.get('qty')).toBe('4')
    expect(result.current.data?.available).toBe(4)
    expect(result.current.data?.allocations[0]?.eventId).toBeNull()
  })

  it('waits for a window and items before a batch check, then sends id:qty pairs', async () => {
    signIn()
    const urls: URL[] = []
    server.use(
      http.get(`${API}/api/v1/equipment/availability`, ({ request }) => {
        urls.push(new URL(request.url))
        return HttpResponse.json({ ...window_, fits: false, items: [] })
      }),
    )
    const { wrapper } = createQueryWrapper()
    const items = [
      { equipmentId: 'q1', quantity: 4 },
      { equipmentId: 'q2', quantity: 1 },
    ]
    const { result, rerender } = renderHook(
      ({ ready }: { ready: boolean }) =>
        useBatchAvailability(ready ? window_.from : undefined, window_.to, ready ? items : []),
      { wrapper, initialProps: { ready: false } },
    )

    expect(result.current.fetchStatus).toBe('idle')
    rerender({ ready: true })
    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(urls).toHaveLength(1)
    expect(urls[0]?.searchParams.get('items')).toBe('q1:4,q2:1')
    expect(availabilityItems([])).toBe('')
  })

  it('updates an item with If-Match and refreshes the detail, lists and availability', async () => {
    signIn()
    let ifMatch: string | null = null
    server.use(
      http.put(`${API}/api/v1/equipment/q1`, ({ request }) => {
        ifMatch = request.headers.get('If-Match')
        return HttpResponse.json(equipmentFixture({ name: 'Handheld microphone', version: '22' }))
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useUpdateEquipment(), { wrapper })

    const input: EquipmentInput = {
      categoryId: 'c1',
      name: 'Handheld microphone',
      sku: 'WIRELE-0A1B2C',
      description: null,
      unitOfMeasure: 'unit',
      dailyRate: '1500.00',
      currency: null,
      isSerialized: false,
      isActive: true,
      initialQuantity: null,
    }
    await act(() => result.current.mutateAsync({ id: 'q1', version: '21', input }))

    expect(ifMatch).toBe('"21"')
    expect(queryClient.getQueryData(queryKeys.equipment.detail('q1'))).toMatchObject({ version: '22' })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.equipment.listAll })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.equipment.availabilityAll })
  })

  it('returns shortage warnings from a stock reduction', async () => {
    signIn()
    let body: unknown
    server.use(
      http.post(`${API}/api/v1/equipment/q1/stock-adjustments`, async ({ request }) => {
        body = await request.json()
        return HttpResponse.json({
          equipment: equipmentFixture({ totalQuantity: 7, capacity: 7 }),
          delta: -3,
          warnings: [{ ...window_, capacity: 7, demand: 10, shortfall: 3 }],
        })
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useAdjustStock(), { wrapper })

    const adjusted = await act(() => result.current.mutateAsync({ id: 'q1', delta: -3, reason: 'Damaged in storage' }))

    expect(body).toEqual({ delta: -3, reason: 'Damaged in storage' })
    expect(adjusted.warnings[0]?.shortfall).toBe(3)
    expect(queryClient.getQueryData(queryKeys.equipment.detail('q1'))).toMatchObject({ totalQuantity: 7 })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.shortagesAll })
  })

  it('reports a missing permission on the categories as 403', async () => {
    signIn()
    server.use(http.get(`${API}/api/v1/equipment-categories`, () => problem(403, 'Forbidden', 'forbidden')))
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useEquipmentCategories(), { wrapper })

    await waitFor(() => {
      expect(result.current.isError).toBe(true)
    })
    expect((result.current.error as ApiError).status).toBe(403)
  })
})

describe('allocation hooks', () => {
  const request = { eventId: 'e1', items: [{ equipmentId: 'q1', quantity: 4 }], ...window_ }

  it('holds equipment with an Idempotency-Key that a retry of the same call reuses', async () => {
    signIn()
    const keys: (string | null)[] = []
    let body: unknown
    server.use(
      http.post(`${API}/api/v1/events/e1/allocations`, async ({ request: req }) => {
        keys.push(req.headers.get('Idempotency-Key'))
        body = await req.json()
        return keys.length === 1
          ? problem(503, 'Unavailable', 'internal')
          : HttpResponse.json(
              { allocations: [allocationFixture()], totalCost: '6000.00', currency: 'LKR' },
              { status: 201 },
            )
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper({ mutationRetry: 1 })
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useAllocateEquipment(), { wrapper })

    const held = await act(() => result.current.mutateAsync(request))

    expect(held.totalCost).toBe('6000.00')
    expect(keys).toHaveLength(2)
    expect(keys[1]).toBe(keys[0])
    expect(body).toEqual({ items: request.items, from: window_.from, to: window_.to })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.allocations.forEvent('e1') })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.equipment.availabilityAll })
  })

  it('reports insufficient stock with every item and whether it fits', async () => {
    signIn()
    server.use(
      http.post(`${API}/api/v1/events/e1/allocations`, () =>
        HttpResponse.json(
          {
            type: 'urn:eventflow:problems:insufficient-stock',
            title: 'Not enough stock for every item in this window.',
            status: 409,
            items: [
              {
                equipmentId: 'q1',
                name: 'Wireless microphone',
                requested: 4,
                capacity: 10,
                peakDemand: 8,
                available: 2,
                fits: false,
              },
            ],
          },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useAllocateEquipment(), { wrapper })

    const error = await result.current.mutateAsync(request).catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).is('insufficient-stock')).toBe(true)
  })

  it('confirms and releases, refreshing the event and the calendar', async () => {
    signIn()
    let releaseBody: unknown
    server.use(
      http.post(`${API}/api/v1/allocations/al1/confirm`, () =>
        HttpResponse.json(allocationFixture({ status: 'Confirmed' })),
      ),
      http.post(`${API}/api/v1/allocations/al1/release`, async ({ request: req }) => {
        releaseBody = await req.json()
        return HttpResponse.json(allocationFixture({ status: 'Released' }))
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const confirm = renderHook(() => useConfirmAllocation(), { wrapper })
    const release = renderHook(() => useReleaseAllocation(), { wrapper })

    expect((await act(() => confirm.result.current.mutateAsync({ id: 'al1' }))).status).toBe('Confirmed')
    expect((await act(() => release.result.current.mutateAsync({ id: 'al1' }))).status).toBe('Released')
    expect(releaseBody).toEqual({ reason: null })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.allocations.forEvent('e1') })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.allocations.all })
  })

  it('records a movement and reads the ledger', async () => {
    signIn()
    let body: unknown
    const summary = { allocated: 4, checkedOut: 2, returned: 0, damaged: 0, lost: 0, outstanding: 2 }
    const movement = {
      id: 'm1',
      allocationId: 'al1',
      type: 'CheckOut',
      quantity: 2,
      equipmentUnitId: null,
      serialNumber: null,
      occurredAt: '2027-03-01T11:00:00Z',
      performedBy: 'u1',
      notes: null,
    }
    server.use(
      http.post(`${API}/api/v1/allocations/al1/movements`, async ({ request: req }) => {
        body = await req.json()
        return HttpResponse.json({ movement, summary }, { status: 201 })
      }),
      http.get(`${API}/api/v1/allocations/al1/movements`, () =>
        HttpResponse.json({ allocationId: 'al1', summary, movements: [movement] }),
      ),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const record = renderHook(() => useRecordMovement(), { wrapper })

    const recorded = await act(() =>
      record.result.current.mutateAsync({ allocationId: 'al1', equipmentId: 'q1', type: 'CheckOut', quantity: 2 }),
    )
    expect(recorded.summary.outstanding).toBe(2)
    expect(body).toEqual({ type: 'CheckOut', quantity: 2, equipmentUnitId: null, notes: null })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.allocations.movements('al1') })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.equipment.detail('q1') })

    const ledger = renderHook(() => useAllocationMovements('al1'), { wrapper })
    await waitFor(() => {
      expect(ledger.result.current.data?.movements).toHaveLength(1)
    })
  })

  it('reads the shortage report for a window', async () => {
    signIn()
    let url: URL | undefined
    server.use(
      http.get(`${API}/api/v1/resources/shortages`, ({ request: req }) => {
        url = new URL(req.url)
        return HttpResponse.json({
          ...window_,
          items: [
            {
              equipmentId: 'q1',
              name: 'Wireless microphone',
              sku: 'WIRELE-0A1B2C',
              capacity: 7,
              segments: [{ ...window_, capacity: 7, demand: 10, shortfall: 3, allocations: [] }],
            },
          ],
        })
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useShortages(window_.from, window_.to), { wrapper })

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(url?.searchParams.get('from')).toBe(window_.from)
    expect(result.current.data?.items[0]?.segments[0]?.shortfall).toBe(3)
  })
})
