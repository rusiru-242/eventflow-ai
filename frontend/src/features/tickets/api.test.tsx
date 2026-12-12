import { act, renderHook, waitFor } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it, vi } from 'vitest'
import { useCheckIn, useTicketQr } from '@/features/tickets/api'
import { ApiError } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import { useAuthStore } from '@/stores/auth-store'
import { problem } from '@/test/auth-fixtures'
import { API, server } from '@/test/msw-server'
import { createQueryWrapper } from '@/test/query-wrapper'

function signIn() {
  useAuthStore.getState().setSession('access-1', '2030-01-01T00:00:00Z')
}

describe('ticket and check-in hooks', () => {
  it('loads the QR payload of a ticket', async () => {
    signIn()
    server.use(
      http.get(`${API}/api/v1/tickets/k1/qr`, () =>
        HttpResponse.json({ ticketId: 'k1', eventId: 'e1', status: 'Valid', payload: '1.a.b.c' }),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useTicketQr('k1'), { wrapper })

    await waitFor(() => {
      expect(result.current.data?.payload).toBe('1.a.b.c')
    })
  })

  it('does not retry a cancelled ticket', async () => {
    signIn()
    let calls = 0
    server.use(
      http.get(`${API}/api/v1/tickets/k1/qr`, () => {
        calls += 1
        return problem(409, 'This ticket was cancelled.', 'ticket-not-valid')
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useTicketQr('k1'), { wrapper })

    await waitFor(() => {
      expect(result.current.isError).toBe(true)
    })
    expect(calls).toBe(1)
    expect((result.current.error as ApiError).is('ticket-not-valid')).toBe(true)
  })

  it('checks a ticket in and refreshes the attendee list; a second scan reports the duplicate', async () => {
    signIn()
    let scans = 0
    server.use(
      http.post(`${API}/api/v1/checkins/scan`, () => {
        scans += 1
        return scans === 1
          ? HttpResponse.json({
              ticketId: 'k1',
              displayName: 'Ann Perera',
              ticketTypeName: 'General',
              checkedInAt: '2027-03-01T12:00:00Z',
            })
          : problem(409, 'This ticket was already checked in.', 'duplicate-check-in')
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useCheckIn(), { wrapper })

    const first = await act(() => result.current.mutateAsync({ eventId: 'e1', payload: '1.a.b.c', deviceInfo: null }))
    const second = await result.current
      .mutateAsync({ eventId: 'e1', payload: '1.a.b.c', deviceInfo: null })
      .catch((e: unknown) => e)

    expect(first.displayName).toBe('Ann Perera')
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.events.attendeesAll('e1') })
    expect((second as ApiError).is('duplicate-check-in')).toBe(true)
    expect(scans).toBe(2)
  })
})
