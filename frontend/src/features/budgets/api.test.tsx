import { act, renderHook, waitFor } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it, vi } from 'vitest'
import {
  useAcceptBudgetSuggestions,
  useAddBudgetItem,
  useBudget,
  useBudgetEvaluation,
  useBudgetRules,
  useBudgetSuggestions,
  useCreateBudget,
  useCreateBudgetRule,
  useExpenses,
  useRecordExpense,
  useRemoveBudgetItem,
  useUpdateBudgetItem,
  useUpdateBudgetLimit,
  useUpdateBudgetRule,
} from '@/features/budgets/api'
import { ApiError } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import type { Budget, BudgetEvaluation, BudgetItem, BudgetRule, Expense } from '@/lib/api/types'
import { useAuthStore } from '@/stores/auth-store'
import { problem } from '@/test/auth-fixtures'
import { API, server } from '@/test/msw-server'
import { createQueryWrapper } from '@/test/query-wrapper'

function signIn() {
  useAuthStore.getState().setSession('access-1', '2030-01-01T00:00:00Z')
}

const evaluation: BudgetEvaluation = {
  total: '0.00',
  limit: '100000.00',
  currency: 'LKR',
  hasBlockingFailures: false,
  warningCount: 0,
  results: [],
  evaluatedAt: '2026-12-01T00:00:00Z',
}

function budgetFixture(overrides: Partial<Budget> = {}): Budget {
  return {
    id: 'b1',
    eventId: 'e1',
    currency: 'LKR',
    totalLimit: '100000.00',
    status: 'Draft',
    lockedAt: null,
    lockedBy: null,
    planned: '0.00',
    actual: '0.00',
    variance: '0.00',
    remaining: '100000.00',
    unassignedActual: '0.00',
    items: [],
    categories: [],
    expenseCount: 0,
    recentExpenses: [],
    evaluation,
    createdAt: '2026-12-01T00:00:00Z',
    updatedAt: '2026-12-01T00:00:00Z',
    version: '7',
    ...overrides,
  }
}

function itemFixture(overrides: Partial<BudgetItem> = {}): BudgetItem {
  return {
    id: 'i1',
    category: 'Catering',
    description: 'Lunch',
    quantity: 120,
    unitCost: '1250.00',
    amount: '150000.00',
    source: 'Manual',
    sourceRef: null,
    createdAt: '2026-12-01T00:00:00Z',
    updatedAt: '2026-12-01T00:00:00Z',
    version: '3',
    ...overrides,
  }
}

function ruleFixture(overrides: Partial<BudgetRule> = {}): BudgetRule {
  return {
    id: 'r1',
    code: 'catering-cap',
    name: 'Catering cap',
    ruleType: 'CategoryShareMax',
    parameters: { category: 'Catering', maxPercent: 40 },
    severity: 'Warning',
    isActive: true,
    createdAt: '2026-12-01T00:00:00Z',
    updatedAt: '2026-12-01T00:00:00Z',
    version: '1',
    ...overrides,
  }
}

describe('budget hooks', () => {
  it('reads the budget, its evaluation and suggestions', async () => {
    signIn()
    server.use(
      http.get(`${API}/api/v1/events/e1/budget`, () => HttpResponse.json(budgetFixture())),
      http.get(`${API}/api/v1/events/e1/budget/evaluation`, () => HttpResponse.json(evaluation)),
      http.get(`${API}/api/v1/events/e1/budget/suggestions`, () =>
        HttpResponse.json({ currency: 'LKR', items: [{ key: 'reservation:v1', amount: '50000.00' }] }),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const budget = renderHook(() => useBudget('e1'), { wrapper })
    const evaluated = renderHook(() => useBudgetEvaluation('e1'), { wrapper })
    const suggested = renderHook(() => useBudgetSuggestions('e1'), { wrapper })

    await waitFor(() => {
      expect(budget.result.current.isSuccess && evaluated.result.current.isSuccess).toBe(true)
      expect(suggested.result.current.isSuccess).toBe(true)
    })
    expect(budget.result.current.data?.remaining).toBe('100000.00')
    expect(evaluated.result.current.data?.hasBlockingFailures).toBe(false)
    expect(suggested.result.current.data?.items[0]?.key).toBe('reservation:v1')
  })

  it('waits for an event id', () => {
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useBudget(undefined), { wrapper })
    expect(result.current.fetchStatus).toBe('idle')
  })

  it('creates a budget and stores the answer', async () => {
    signIn()
    let body: unknown
    server.use(
      http.post(`${API}/api/v1/events/e1/budget`, async ({ request }) => {
        body = await request.json()
        return HttpResponse.json(budgetFixture(), { status: 201 })
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useCreateBudget(), { wrapper })

    await act(() => result.current.mutateAsync({ eventId: 'e1', totalLimit: '100000.00' }))

    expect(body).toEqual({ totalLimit: '100000.00' })
    expect(queryClient.getQueryData(queryKeys.budgets.detail('e1'))).toMatchObject({ id: 'b1' })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.budgets.evaluation('e1') })
  })

  it('changes the limit with If-Match and reports a locked budget', async () => {
    signIn()
    let header: string | null = null
    let calls = 0
    server.use(
      http.put(`${API}/api/v1/events/e1/budget`, ({ request }) => {
        header = request.headers.get('If-Match')
        calls += 1
        return calls === 1
          ? HttpResponse.json(budgetFixture({ totalLimit: '90000.00', version: '8' }))
          : problem(409, 'The budget is locked.', 'budget-locked')
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useUpdateBudgetLimit(), { wrapper })

    const updated = await act(() => result.current.mutateAsync({ eventId: 'e1', totalLimit: '90000.00', version: '7' }))
    const error = await result.current
      .mutateAsync({ eventId: 'e1', totalLimit: '80000.00', version: '8' })
      .catch((e: unknown) => e)

    expect(updated.totalLimit).toBe('90000.00')
    expect(header).toBe('"8"')
    expect((error as ApiError).is('budget-locked')).toBe(true)
  })

  it('accepts suggestions by key', async () => {
    signIn()
    let body: unknown
    server.use(
      http.post(`${API}/api/v1/events/e1/budget/suggestions/accept`, async ({ request }) => {
        body = await request.json()
        return HttpResponse.json(budgetFixture({ planned: '50000.00' }))
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useAcceptBudgetSuggestions(), { wrapper })

    await act(() => result.current.mutateAsync({ eventId: 'e1', keys: ['reservation:v1'] }))

    expect(body).toEqual({ keys: ['reservation:v1'] })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.budgets.suggestions('e1') })
  })

  it('adds, changes and removes lines, refreshing the budget', async () => {
    signIn()
    const ifMatchHeaders: (string | null)[] = []
    let removed = false
    server.use(
      http.post(`${API}/api/v1/events/e1/budget/items`, () => HttpResponse.json(itemFixture(), { status: 201 })),
      http.put(`${API}/api/v1/events/e1/budget/items/i1`, ({ request }) => {
        ifMatchHeaders.push(request.headers.get('If-Match'))
        return HttpResponse.json(itemFixture({ quantity: 100, amount: '125000.00', version: '4' }))
      }),
      http.delete(`${API}/api/v1/events/e1/budget/items/i1`, ({ request }) => {
        ifMatchHeaders.push(request.headers.get('If-Match'))
        removed = true
        return new HttpResponse(null, { status: 204 })
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const add = renderHook(() => useAddBudgetItem(), { wrapper })
    const update = renderHook(() => useUpdateBudgetItem(), { wrapper })
    const remove = renderHook(() => useRemoveBudgetItem(), { wrapper })
    const input = { category: 'Catering' as const, description: 'Lunch', quantity: 100, unitCost: '1250.00' }

    expect((await act(() => add.result.current.mutateAsync({ eventId: 'e1', input }))).amount).toBe('150000.00')
    expect(
      (await act(() => update.result.current.mutateAsync({ eventId: 'e1', itemId: 'i1', input, version: '3' }))).amount,
    ).toBe('125000.00')
    await act(() => remove.result.current.mutateAsync({ eventId: 'e1', itemId: 'i1' }))

    expect(removed).toBe(true)
    expect(ifMatchHeaders).toEqual(['"3"', null])
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.budgets.detail('e1') })
  })

  it('reports not-editable while the event is under review', async () => {
    signIn()
    server.use(
      http.post(`${API}/api/v1/events/e1/budget/items`, () =>
        problem(409, 'The budget cannot change now.', 'not-editable'),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useAddBudgetItem(), { wrapper })

    const error = await result.current
      .mutateAsync({
        eventId: 'e1',
        input: { category: 'Other', description: 'x', quantity: 1, unitCost: '1.00' },
      })
      .catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).is('not-editable')).toBe(true)
  })
})

describe('expense hooks', () => {
  const expense: Expense = {
    id: 'x1',
    budgetItemId: null,
    amount: '1500.00',
    currency: 'LKR',
    incurredAt: '2027-03-01T10:00:00Z',
    description: 'Taxi',
    recordedBy: 'u1',
    createdAt: '2027-03-01T11:00:00Z',
  }

  it('lists expenses with paging', async () => {
    signIn()
    let url: URL | undefined
    server.use(
      http.get(`${API}/api/v1/events/e1/expenses`, ({ request }) => {
        url = new URL(request.url)
        return HttpResponse.json({ items: [expense], page: 2, pageSize: 10, totalCount: 11, totalPages: 2 })
      }),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useExpenses('e1', { page: 2, pageSize: 10 }), { wrapper })

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    expect(url?.searchParams.get('page')).toBe('2')
    expect(url?.searchParams.get('pageSize')).toBe('10')
  })

  it('records an expense with an Idempotency-Key that a retry reuses', async () => {
    signIn()
    const keys: (string | null)[] = []
    server.use(
      http.post(`${API}/api/v1/events/e1/expenses`, ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key'))
        return keys.length === 1 ? problem(503, 'Unavailable', 'internal') : HttpResponse.json(expense, { status: 201 })
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper({ mutationRetry: 1 })
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const { result } = renderHook(() => useRecordExpense(), { wrapper })

    const recorded = await act(() =>
      result.current.mutateAsync({
        eventId: 'e1',
        input: { amount: '1500.00', incurredAt: '2027-03-01T10:00:00Z', description: 'Taxi' },
      }),
    )

    expect(recorded.amount).toBe('1500.00')
    expect(keys).toHaveLength(2)
    expect(keys[0]).toBeTruthy()
    expect(keys[1]).toBe(keys[0])
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.budgets.detail('e1') })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.budgets.expensesAll('e1') })
  })
})

describe('budget rule hooks', () => {
  it('lists, creates and updates rules, refreshing every budget evaluation', async () => {
    signIn()
    let ifMatchHeader: string | null = null
    server.use(
      http.get(`${API}/api/v1/budget-rules`, () => HttpResponse.json([ruleFixture()])),
      http.post(`${API}/api/v1/budget-rules`, () => HttpResponse.json(ruleFixture(), { status: 201 })),
      http.put(`${API}/api/v1/budget-rules/r1`, ({ request }) => {
        ifMatchHeader = request.headers.get('If-Match')
        return HttpResponse.json(ruleFixture({ isActive: false, version: '2' }))
      }),
    )
    const { wrapper, queryClient } = createQueryWrapper()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const list = renderHook(() => useBudgetRules(), { wrapper })
    const create = renderHook(() => useCreateBudgetRule(), { wrapper })
    const update = renderHook(() => useUpdateBudgetRule(), { wrapper })

    await waitFor(() => {
      expect(list.result.current.data).toHaveLength(1)
    })
    const input = {
      name: 'Catering cap',
      ruleType: 'CategoryShareMax' as const,
      parameters: { category: 'Catering', maxPercent: 40 },
      severity: 'Warning' as const,
    }
    await act(() => create.result.current.mutateAsync({ ...input, code: 'catering-cap' }))
    const updated = await act(() =>
      update.result.current.mutateAsync({ id: 'r1', input: { ...input, isActive: false }, version: '1' }),
    )

    expect(updated.isActive).toBe(false)
    expect(ifMatchHeader).toBe('"1"')
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.budgetRules })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.budgets.all })
  })

  it('reports invalid parameters with their errors', async () => {
    signIn()
    server.use(
      http.post(`${API}/api/v1/budget-rules`, () =>
        HttpResponse.json(
          {
            type: 'urn:eventflow:problems:invalid-rule-parameters',
            title: 'The rule parameters are not valid.',
            status: 422,
            errors: { 'parameters.maxPercent': ['Must be greater than 0 and at most 100.'] },
          },
          { status: 422, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    const { wrapper } = createQueryWrapper()
    const { result } = renderHook(() => useCreateBudgetRule(), { wrapper })

    const error = await result.current
      .mutateAsync({
        code: 'x',
        name: 'x',
        ruleType: 'CategoryShareMax',
        parameters: { category: 'Catering', maxPercent: 0 },
        severity: 'Blocking',
      })
      .catch((e: unknown) => e)

    expect((error as ApiError).is('invalid-rule-parameters')).toBe(true)
  })
})
