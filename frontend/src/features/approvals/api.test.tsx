import { act, renderHook, waitFor } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it, vi } from 'vitest'
import {
  useApproval,
  useApprovalPolicies,
  useApprovals,
  useCreateApprovalPolicy,
  useDecideApproval,
  useScheduleEvent,
  useSubmitForApproval,
  useUpdateApprovalPolicy,
} from '@/features/approvals/api'
import { ApiError } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import type { ApprovalPolicy, ApprovalSummary } from '@/lib/api/types'
import { useAuthStore } from '@/stores/auth-store'
import { problem } from '@/test/auth-fixtures'
import { API, server } from '@/test/msw-server'
import { createQueryWrapper } from '@/test/query-wrapper'

function signIn() {
  useAuthStore.getState().setSession('access-1', '2030-01-01T00:00:00Z')
}

function summaryFixture(overrides: Partial<ApprovalSummary> = {}): ApprovalSummary {
  return {
    id: 'a1',
    eventId: 'e1',
    eventTitle: 'Tech Summit',
    eventStatus: 'UnderReview',
    organizerId: 'u1',
    organizerName: 'Olivia Organizer',
    eventStartsAt: '2027-03-01T04:00:00Z',
    eventEndsAt: '2027-03-01T12:00:00Z',
    status: 'Pending',
    policyId: 'p1',
    policyName: 'Default',
    requiredRoleId: 'r1',
    requiredRole: 'Approver',
    minApprovals: 1,
    approvals: 0,
    requestedBy: 'u1',
    requestedAt: '2026-12-01T00:00:00Z',
    closedAt: null,
    budgetPlanned: '50000.00',
    currency: 'LKR',
    ...overrides,
  }
}

function policyFixture(overrides: Partial<ApprovalPolicy> = {}): ApprovalPolicy {
  return {
    id: 'p1',
    name: 'Large events',
    appliesTo: 'ManualEvent',
    condition: { all: [{ field: 'event.expectedAttendance', op: 'gte', value: 500 }] },
    requiredRoleId: 'r1',
    requiredRole: 'Approver',
    minApprovals: 2,
    sortOrder: 10,
    isActive: true,
    createdAt: '2026-12-01T00:00:00Z',
    updatedAt: '2026-12-01T00:00:00Z',
    version: '1',
    ...overrides,
  }
}

describe('organizer approval hooks', () => {
  it('submits for approval and refreshes the event, inbox, budget and holds', async () => {
    signIn()
    server.use(
      http.post(`${API}/api/v1/events/e1/submit-for-approval`, () =>
        HttpResponse.json({ request: summaryFixture(), warnings: [], holdsExtended: [] }),
      ),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useSubmitForApproval(), { wrapper })

    const submitted = await act(() => result.current.mutateAsync({ eventId: 'e1' }))

    expect(submitted.request.status).toBe('Pending')
    for (const queryKey of [
      queryKeys.events.detail('e1'),
      queryKeys.events.history('e1'),
      queryKeys.events.mineAll,
      queryKeys.approvals.all,
      queryKeys.budgets.detail('e1'),
      queryKeys.reservations.forEvent('e1'),
      queryKeys.allocations.forEvent('e1'),
    ]) {
      expect(invalidate).toHaveBeenCalledWith({ queryKey })
    }
  })

  it('reports what blocks a submission', async () => {
    signIn()
    server.use(
      http.post(`${API}/api/v1/events/e1/submit-for-approval`, () =>
        HttpResponse.json(
          {
            type: 'urn:eventflow:problems:not-ready-for-approval',
            title: 'The event is not ready for approval.',
            status: 409,
            problems: ['The event needs a venue reservation covering its dates.'],
            ruleFailures: [],
          },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useSubmitForApproval(), { wrapper })

    const error = await result.current.mutateAsync({ eventId: 'e1' }).catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).is('not-ready-for-approval')).toBe(true)
  })

  it('schedules an approved event and reports a second call as invalid-state', async () => {
    signIn()
    let calls = 0
    server.use(
      http.post(`${API}/api/v1/events/e1/schedule`, () => {
        calls += 1
        return calls === 1
          ? HttpResponse.json({
              eventId: 'e1',
              status: 'Scheduled',
              budgetId: 'b1',
              budgetStatus: 'Locked',
              lockedAt: '2026-12-02T00:00:00Z',
              reservationId: 'rv1',
              allocationIds: ['al1'],
            })
          : problem(409, 'The event is already scheduled.', 'invalid-state')
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useScheduleEvent(), { wrapper })

    const scheduled = await act(() => result.current.mutateAsync({ eventId: 'e1' }))
    const error = await result.current.mutateAsync({ eventId: 'e1' }).catch((e: unknown) => e)

    expect(scheduled.budgetStatus).toBe('Locked')
    expect((error as ApiError).is('invalid-state')).toBe(true)
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.publicEvents.all })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.budgets.detail('e1') })
  })
})

describe('approver hooks', () => {
  it('lists the inbox with filters', async () => {
    signIn()
    let url: URL | undefined
    server.use(
      http.get(`${API}/api/v1/approvals`, ({ request }) => {
        url = new URL(request.url)
        return HttpResponse.json({ items: [summaryFixture()], page: 1, pageSize: 20, totalCount: 1, totalPages: 1 })
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useApprovals({ status: 'Pending', mine: false }), { wrapper })

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(url?.searchParams.get('status')).toBe('Pending')
    expect(url?.searchParams.get('mine')).toBe('false')
    expect(result.current.data?.items[0]?.eventTitle).toBe('Tech Summit')
  })

  it('reads one request and waits for an id', async () => {
    signIn()
    server.use(
      http.get(`${API}/api/v1/approvals/a1`, () =>
        HttpResponse.json({ request: summaryFixture(), decisions: [], allocations: [] }),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const idle = renderHook(() => useApproval(undefined), { wrapper })
    const { result } = renderHook(() => useApproval('a1'), { wrapper })

    expect(idle.result.current.fetchStatus).toBe('idle')
    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(result.current.data?.request.id).toBe('a1')
  })

  it('records a decision and refreshes the inbox and the event', async () => {
    signIn()
    let body: unknown
    server.use(
      http.post(`${API}/api/v1/approvals/a1/decisions`, async ({ request }) => {
        body = await request.json()
        return HttpResponse.json({
          request: summaryFixture({ status: 'Approved', approvals: 1, eventStatus: 'Approved' }),
          decision: {
            id: 'd1',
            approverId: 'u2',
            approverName: 'Avery Approver',
            roleId: 'r1',
            roleName: 'Approver',
            decision: 'Approve',
            comment: null,
            isOverride: false,
            decidedAt: '2026-12-02T00:00:00Z',
          },
        })
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useDecideApproval(), { wrapper })

    const decided = await act(() => result.current.mutateAsync({ id: 'a1', input: { decision: 'Approve' } }))

    expect(decided.request.status).toBe('Approved')
    expect(body).toEqual({ decision: 'Approve', comment: null, override: false })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.approvals.all })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.events.detail('e1') })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.events.history('e1') })
  })

  it('reports self-approval', async () => {
    signIn()
    server.use(
      http.post(`${API}/api/v1/approvals/a1/decisions`, () =>
        problem(403, 'You cannot decide on your own event.', 'self-approval'),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useDecideApproval(), { wrapper })

    const error = await result.current
      .mutateAsync({ id: 'a1', input: { decision: 'Approve', override: true, comment: 'urgent' } })
      .catch((e: unknown) => e)

    expect((error as ApiError).is('self-approval')).toBe(true)
  })
})

describe('approval policy hooks', () => {
  it('lists, creates and updates policies', async () => {
    signIn()
    let ifMatchHeader: string | null = null
    server.use(
      http.get(`${API}/api/v1/approval-policies`, () => HttpResponse.json([policyFixture()])),
      http.post(`${API}/api/v1/approval-policies`, () => HttpResponse.json(policyFixture(), { status: 201 })),
      http.put(`${API}/api/v1/approval-policies/p1`, ({ request }) => {
        ifMatchHeader = request.headers.get('If-Match')
        return HttpResponse.json(policyFixture({ isActive: false, version: '2' }))
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const list = renderHook(() => useApprovalPolicies(), { wrapper })
    const create = renderHook(() => useCreateApprovalPolicy(), { wrapper })
    const update = renderHook(() => useUpdateApprovalPolicy(), { wrapper })

    await waitFor(() => {
      expect(list.result.current.data).toHaveLength(1)
    })
    const input = {
      name: 'Large events',
      appliesTo: 'ManualEvent' as const,
      condition: { all: [{ field: 'event.expectedAttendance', op: 'gte', value: 500 }] },
      requiredRole: 'Approver',
      minApprovals: 2,
    }
    await act(() => create.result.current.mutateAsync(input))
    const updated = await act(() =>
      update.result.current.mutateAsync({ id: 'p1', input: { ...input, isActive: false }, version: '1' }),
    )

    expect(updated.isActive).toBe(false)
    expect(ifMatchHeader).toBe('"1"')
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.approvalPolicies })
  })
})
