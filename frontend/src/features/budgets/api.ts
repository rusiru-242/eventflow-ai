import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import {
  idempotencyKeyFor,
  ifMatch,
  toQuery,
  type Budget,
  type BudgetEvaluation,
  type BudgetItem,
  type BudgetItemInput,
  type BudgetRule,
  type BudgetRuleCreateInput,
  type BudgetRuleUpdateInput,
  type BudgetSuggestions,
  type Expense,
  type ExpenseInput,
  type ExpensePage,
  type PageParams,
} from '@/lib/api/types'

const budgetPath = (eventId: string) => `/api/v1/events/${eventId}/budget`
const expensesPath = (eventId: string) => `/api/v1/events/${eventId}/expenses`
const RULES = '/api/v1/budget-rules'

/** Refreshes what a change to the budget's lines or limit can move: the budget, its evaluation and suggestions. */
function invalidateBudget(queryClient: QueryClient, eventId: string) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: queryKeys.budgets.detail(eventId) }),
    queryClient.invalidateQueries({ queryKey: queryKeys.budgets.evaluation(eventId) }),
    queryClient.invalidateQueries({ queryKey: queryKeys.budgets.suggestions(eventId) }),
  ])
}

// ---- Budget (events.manage_own / budgets.read_any / budgets.manage_any) ----------------------------------------

/**
 * The event's budget: limit, lines, planned/actual/variance/remaining (money strings), category totals, the 20 most
 * recent expenses and the current rule evaluation. 404 until a budget is created.
 */
export function useBudget(eventId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.budgets.detail(eventId ?? ''),
    queryFn: ({ signal }) => apiRequest<Budget>(budgetPath(eventId ?? ''), { signal }),
    enabled: Boolean(eventId),
  })
}

/** Runs the active budget rules against the current lines (Blocking failures stop submission and scheduling). */
export function useBudgetEvaluation(eventId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.budgets.evaluation(eventId ?? ''),
    queryFn: ({ signal }) => apiRequest<BudgetEvaluation>(`${budgetPath(eventId ?? '')}/evaluation`, { signal }),
    enabled: Boolean(eventId),
  })
}

/** Lines suggested from the event's venue reservation and equipment allocations (nothing is added until accepted). */
export function useBudgetSuggestions(eventId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.budgets.suggestions(eventId ?? ''),
    queryFn: ({ signal }) => apiRequest<BudgetSuggestions>(`${budgetPath(eventId ?? '')}/suggestions`, { signal }),
    enabled: Boolean(eventId),
  })
}

function useBudgetAnswer<TVariables extends { eventId: string }>(
  mutationFn: (variables: TVariables) => Promise<Budget>,
) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: (budget, { eventId }) => {
      queryClient.setQueryData(queryKeys.budgets.detail(eventId), budget)
      return invalidateBudget(queryClient, eventId)
    },
  })
}

/** Errors to expect: `budget-exists`, `not-editable`. */
export function useCreateBudget() {
  return useBudgetAnswer(({ eventId, totalLimit }: { eventId: string; totalLimit: string }) =>
    apiRequest<Budget>(budgetPath(eventId), { method: 'POST', body: { totalLimit } }),
  )
}

/** Needs the budget's version (If-Match). Errors to expect: `budget-locked`, `not-editable`, 412. */
export function useUpdateBudgetLimit() {
  return useBudgetAnswer(({ eventId, totalLimit, version }: { eventId: string; totalLimit: string; version: string }) =>
    apiRequest<Budget>(budgetPath(eventId), { method: 'PUT', body: { totalLimit }, headers: ifMatch(version) }),
  )
}

/** Adds lines from suggestion keys, snapshotting today's unit costs. */
export function useAcceptBudgetSuggestions() {
  return useBudgetAnswer(({ eventId, keys }: { eventId: string; keys: string[] }) =>
    apiRequest<Budget>(`${budgetPath(eventId)}/suggestions/accept`, { method: 'POST', body: { keys } }),
  )
}

// ---- Budget lines ------------------------------------------------------------------------------------------

function useItemMutation<TVariables extends { eventId: string }, TResult>(
  mutationFn: (variables: TVariables) => Promise<TResult>,
) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: (_result, { eventId }) => invalidateBudget(queryClient, eventId),
  })
}

/** Errors to expect: `budget-locked` (scheduled), `not-editable` (under review, approved or closed). */
export function useAddBudgetItem() {
  return useItemMutation(({ eventId, input }: { eventId: string; input: BudgetItemInput }) =>
    apiRequest<BudgetItem>(`${budgetPath(eventId)}/items`, { method: 'POST', body: input }),
  )
}

/** Needs the item's version (If-Match); the amount is recomputed by the API. */
export function useUpdateBudgetItem() {
  return useItemMutation(
    ({
      eventId,
      itemId,
      input,
      version,
    }: {
      eventId: string
      itemId: string
      input: BudgetItemInput
      version: string
    }) =>
      apiRequest<BudgetItem>(`${budgetPath(eventId)}/items/${itemId}`, {
        method: 'PUT',
        body: input,
        headers: ifMatch(version),
      }),
  )
}

/** The line is kept for the record but no longer counts. If-Match is optional. */
export function useRemoveBudgetItem() {
  return useItemMutation(({ eventId, itemId, version }: { eventId: string; itemId: string; version?: string }) =>
    apiRequest<undefined>(`${budgetPath(eventId)}/items/${itemId}`, {
      method: 'DELETE',
      headers: version ? ifMatch(version) : undefined,
    }),
  )
}

// ---- Expenses ----------------------------------------------------------------------------------------------

export function useExpenses(eventId: string | undefined, params: PageParams = {}) {
  return useQuery({
    queryKey: queryKeys.budgets.expenses(eventId ?? '', params),
    queryFn: ({ signal }) =>
      apiRequest<ExpensePage>(`${expensesPath(eventId ?? '')}${toQuery({ ...params })}`, { signal }),
    enabled: Boolean(eventId),
  })
}

/**
 * Records an actual cost with an Idempotency-Key that retries of the same call reuse. Allowed once the event is
 * Scheduled, Published or Completed (`expenses-not-allowed` before).
 */
export function useRecordExpense() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (variables: { eventId: string; input: ExpenseInput }) =>
      apiRequest<Expense>(expensesPath(variables.eventId), {
        method: 'POST',
        body: variables.input,
        headers: idempotencyKeyFor(variables),
      }),
    onSuccess: (_expense, { eventId }) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.budgets.detail(eventId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.budgets.expensesAll(eventId) }),
      ]),
  })
}

// ---- Budget rules (budget_rules.manage; listing also budgets.read_any) ----------------------------------------

export function useBudgetRules() {
  return useQuery({
    queryKey: queryKeys.budgetRules,
    queryFn: ({ signal }) => apiRequest<BudgetRule[]>(RULES, { signal }),
  })
}

function useRuleMutation<TVariables>(mutationFn: (variables: TVariables) => Promise<BudgetRule>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.budgetRules }),
        queryClient.invalidateQueries({ queryKey: queryKeys.budgets.all }),
      ]),
  })
}

/** Errors to expect: `duplicate-code`, `invalid-rule-parameters` (422 with `errors`). */
export function useCreateBudgetRule() {
  return useRuleMutation((input: BudgetRuleCreateInput) =>
    apiRequest<BudgetRule>(RULES, { method: 'POST', body: input }),
  )
}

/** Rules are deactivated (isActive false), never deleted. If-Match is optional. */
export function useUpdateBudgetRule() {
  return useRuleMutation(({ id, input, version }: { id: string; input: BudgetRuleUpdateInput; version?: string }) =>
    apiRequest<BudgetRule>(`${RULES}/${id}`, {
      method: 'PUT',
      body: input,
      headers: version ? ifMatch(version) : undefined,
    }),
  )
}
