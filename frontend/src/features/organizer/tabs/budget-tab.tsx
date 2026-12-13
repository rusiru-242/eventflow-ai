import { zodResolver } from '@hookform/resolvers/zod'
import { CircleCheck, CircleX, Loader2, Trash2, TriangleAlert, Wallet } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { FormAlert, FormField } from '@/components/form-field'
import { Section } from '@/components/section'
import { StatCard } from '@/components/stat-card'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { applyApiError } from '@/features/auth/form-errors'
import {
  useAcceptBudgetSuggestions,
  useAddBudgetItem,
  useBudget,
  useBudgetSuggestions,
  useCreateBudget,
  useRemoveBudgetItem,
  useUpdateBudgetLimit,
} from '@/features/budgets/api'
import { moneySchema } from '@/features/events/schemas'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { isStale, toastMutationError } from '@/features/organizer/feedback'
import { selectClass } from '@/features/organizer/ui'
import { ApiError } from '@/lib/api-client'
import type { Budget, BudgetCategory, RuleResult } from '@/lib/api/types'
import { formatMoney } from '@/lib/dates'
import { cn } from '@/lib/utils'

const CATEGORIES: BudgetCategory[] = ['Venue', 'Equipment', 'Catering', 'Staffing', 'Marketing', 'Other']
const EDITABLE = new Set(['Draft', 'ChangesRequested', 'PlanningFailed', 'ProposalReady'])

/** Money as text without "Free" for zero (a budget of 0 is not free). */
function money(amount: string, currency: string): string {
  return Number(amount) === 0 ? `${currency} 0.00` : formatMoney(amount, currency)
}

export function BudgetTab({ event, onReload }: TabProps) {
  const budget = useBudget(event.id)
  const editable = EDITABLE.has(event.status)

  if (budget.isPending) return <LoadingState label="Loading the budget…" rows={4} />
  if (budget.isError) {
    if (budget.error instanceof ApiError && budget.error.status === 404) {
      return editable ? (
        <CreateBudget eventId={event.id} />
      ) : (
        <EmptyState
          icon={Wallet}
          title="No budget"
          description="This event has no budget."
          className="rounded-xl border border-dashed"
        />
      )
    }
    return <ErrorState error={budget.error} onRetry={() => void budget.refetch()} />
  }

  const data = budget.data
  const locked = data.status === 'Locked'
  return (
    <div className="flex flex-col gap-8">
      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <StatCard
          label="Limit"
          value={money(data.totalLimit, data.currency)}
          hint={<StatusBadge domain="budget" status={data.status} />}
        />
        <StatCard label="Planned" value={money(data.planned, data.currency)} />
        <StatCard label="Remaining" value={money(data.remaining, data.currency)} />
        <StatCard label="Spent" value={money(data.actual, data.currency)} />
      </div>
      <Section
        title="Rules"
        description="Blocking failures stop submission and scheduling; warnings are shown to approvers."
      >
        <RuleList results={data.evaluation.results} />
      </Section>
      <div className="grid gap-8 lg:grid-cols-[1fr_360px]">
        <Section title="Lines">
          <BudgetLines budget={data} eventId={event.id} editable={editable && !locked} />
        </Section>
        {editable && !locked ? (
          <div className="flex flex-col gap-8">
            <Section title="Limit">
              <LimitForm
                budget={data}
                eventId={event.id}
                onReload={() => {
                  void budget.refetch()
                  onReload()
                }}
              />
            </Section>
            <Section title="Add a line">
              <ItemForm eventId={event.id} />
            </Section>
          </div>
        ) : null}
      </div>
      {editable && !locked ? <Suggestions eventId={event.id} /> : null}
    </div>
  )
}

function CreateBudget({ eventId }: { eventId: string }) {
  const create = useCreateBudget()
  const form = useForm<{ totalLimit: string }>({
    resolver: zodResolver(z.object({ totalLimit: moneySchema })),
    defaultValues: { totalLimit: '' },
  })
  const onSubmit = form.handleSubmit(async (values) => {
    try {
      await create.mutateAsync({ eventId, totalLimit: values.totalLimit })
      toast.success('Budget created.')
    } catch (error) {
      applyApiError(error, form.setError, ['totalLimit'])
    }
  })
  return (
    <Section
      title="Create a budget"
      description="Approval needs a budget with at least one line. It is in the platform currency."
    >
      <form
        noValidate
        onSubmit={(e) => void onSubmit(e)}
        className="flex max-w-md flex-col gap-4 rounded-xl border bg-card p-5"
      >
        <FormAlert message={form.formState.errors.root?.message} />
        <FormField
          id="budget-limit"
          label="Total limit"
          inputMode="decimal"
          error={form.formState.errors.totalLimit?.message}
          {...form.register('totalLimit')}
        />
        <Button type="submit" className="self-start" disabled={form.formState.isSubmitting}>
          {form.formState.isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
          Create budget
        </Button>
      </form>
    </Section>
  )
}

function RuleList({ results }: { results: RuleResult[] }) {
  if (results.length === 0) return <p className="text-sm text-muted-foreground">No budget rules are active.</p>
  return (
    <ul className="flex flex-col divide-y rounded-xl border bg-card">
      {results.map((result) => {
        const Icon = result.passed ? CircleCheck : result.severity === 'Blocking' ? CircleX : TriangleAlert
        return (
          <li key={result.ruleCode} className="flex gap-3 p-4 text-sm">
            <Icon
              className={cn(
                'mt-0.5 size-4 shrink-0',
                result.passed
                  ? 'text-status-success-foreground'
                  : result.severity === 'Blocking'
                    ? 'text-destructive'
                    : 'text-status-warning-foreground',
              )}
              aria-hidden="true"
            />
            <span className="flex flex-col">
              <span className="font-medium">
                {result.ruleName}{' '}
                <span className="font-normal text-muted-foreground">
                  ({result.passed ? 'passed' : result.severity === 'Blocking' ? 'blocking' : 'warning'})
                </span>
              </span>
              <span className="text-muted-foreground">{result.message}</span>
            </span>
          </li>
        )
      })}
    </ul>
  )
}

function BudgetLines({ budget, eventId, editable }: { budget: Budget; eventId: string; editable: boolean }) {
  const remove = useRemoveBudgetItem()
  if (budget.items.length === 0)
    return (
      <EmptyState
        title="No lines yet"
        description="Add lines or accept the suggestions below."
        className="rounded-xl border border-dashed"
      />
    )
  return (
    <div className="overflow-x-auto rounded-xl border bg-card">
      <Table aria-label="Budget lines">
        <TableHeader>
          <TableRow>
            <TableHead>Category</TableHead>
            <TableHead>Description</TableHead>
            <TableHead className="text-right">Qty</TableHead>
            <TableHead className="text-right">Amount</TableHead>
            {editable ? (
              <TableHead>
                <span className="sr-only">Actions</span>
              </TableHead>
            ) : null}
          </TableRow>
        </TableHeader>
        <TableBody>
          {budget.items.map((item) => (
            <TableRow key={item.id}>
              <TableCell>{item.category}</TableCell>
              <TableCell>{item.description}</TableCell>
              <TableCell className="text-right tabular-nums">{item.quantity}</TableCell>
              <TableCell className="text-right tabular-nums">{money(item.amount, budget.currency)}</TableCell>
              {editable ? (
                <TableCell className="text-right">
                  <ConfirmDialog
                    trigger={
                      <Button variant="ghost" size="icon" aria-label={`Remove ${item.description}`}>
                        <Trash2 aria-hidden="true" />
                      </Button>
                    }
                    title="Remove this line?"
                    description={`“${item.description}” no longer counts towards the budget.`}
                    confirmLabel="Remove"
                    destructive
                    onConfirm={() => {
                      remove.mutate(
                        { eventId, itemId: item.id, version: item.version },
                        {
                          onSuccess: () => toast.success('Line removed.'),
                          onError: (error) => {
                            toastMutationError(error)
                          },
                        },
                      )
                    }}
                  />
                </TableCell>
              ) : null}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </div>
  )
}

function LimitForm({ budget, eventId, onReload }: { budget: Budget; eventId: string; onReload: () => void }) {
  const update = useUpdateBudgetLimit()
  const form = useForm<{ totalLimit: string }>({
    resolver: zodResolver(z.object({ totalLimit: moneySchema })),
    values: { totalLimit: budget.totalLimit },
  })
  const onSubmit = form.handleSubmit(async (values) => {
    try {
      await update.mutateAsync({ eventId, totalLimit: values.totalLimit, version: budget.version })
      toast.success('Limit saved.')
    } catch (error) {
      if (isStale(error)) toastMutationError(error, onReload)
      else applyApiError(error, form.setError, ['totalLimit'])
    }
  })
  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-4 rounded-xl border bg-card p-5">
      <FormAlert message={form.formState.errors.root?.message} />
      <FormField
        id="budget-limit-edit"
        label={`Total limit (${budget.currency})`}
        inputMode="decimal"
        error={form.formState.errors.totalLimit?.message}
        {...form.register('totalLimit')}
      />
      <Button
        type="submit"
        variant="outline"
        className="self-start"
        disabled={form.formState.isSubmitting || !form.formState.isDirty}
      >
        Save limit
      </Button>
    </form>
  )
}

const itemSchema = z.object({
  category: z.enum(['Venue', 'Equipment', 'Catering', 'Staffing', 'Marketing', 'Other']),
  description: z.string().trim().min(1, 'Describe the line.').max(200, 'Use at most 200 characters.'),
  quantity: z.number({ error: 'Enter a quantity.' }).positive('More than 0.').max(1_000_000),
  unitCost: moneySchema,
})
type ItemValues = z.infer<typeof itemSchema>

function ItemForm({ eventId }: { eventId: string }) {
  const add = useAddBudgetItem()
  const empty: ItemValues = { category: 'Catering', description: '', quantity: 1, unitCost: '' }
  const form = useForm<ItemValues>({ resolver: zodResolver(itemSchema), defaultValues: empty })
  const { register, formState } = form
  const onSubmit = form.handleSubmit(async (values) => {
    try {
      await add.mutateAsync({ eventId, input: values })
      form.reset(empty)
      toast.success('Line added.')
    } catch (error) {
      applyApiError(error, form.setError, ['category', 'description', 'quantity', 'unitCost'])
    }
  })
  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-4 rounded-xl border bg-card p-5">
      <FormAlert message={formState.errors.root?.message} />
      <div className="flex flex-col gap-2">
        <Label htmlFor="item-category">Category</Label>
        <select id="item-category" className={cn(selectClass, 'w-full')} {...register('category')}>
          {CATEGORIES.map((category) => (
            <option key={category} value={category}>
              {category}
            </option>
          ))}
        </select>
      </div>
      <FormField
        id="item-description"
        label="Description"
        error={formState.errors.description?.message}
        {...register('description')}
      />
      <div className="grid grid-cols-2 gap-3">
        <FormField
          id="item-quantity"
          type="number"
          step="any"
          min={0}
          label="Quantity"
          error={formState.errors.quantity?.message}
          {...register('quantity', { valueAsNumber: true })}
        />
        <FormField
          id="item-unit-cost"
          label="Unit cost"
          inputMode="decimal"
          error={formState.errors.unitCost?.message}
          {...register('unitCost')}
        />
      </div>
      <Button type="submit" variant="outline" className="self-start" disabled={formState.isSubmitting}>
        Add line
      </Button>
    </form>
  )
}

function Suggestions({ eventId }: { eventId: string }) {
  const suggestions = useBudgetSuggestions(eventId)
  const accept = useAcceptBudgetSuggestions()
  const [picked, setPicked] = useState<string[]>([])
  if (suggestions.isPending || suggestions.isError) return null
  const open = suggestions.data.items.filter((s) => !s.upToDate)
  if (open.length === 0) return null
  return (
    <Section
      title="Suggested lines"
      description="From your venue reservation and equipment, at today's rates. Nothing is added until you accept."
    >
      <ul className="flex flex-col divide-y rounded-xl border bg-card">
        {open.map((suggestion) => (
          <li key={suggestion.key} className="flex items-center gap-3 p-4 text-sm">
            <input
              id={`suggestion-${suggestion.key}`}
              type="checkbox"
              className="size-4 accent-primary"
              checked={picked.includes(suggestion.key)}
              onChange={(e) => {
                setPicked((current) =>
                  e.target.checked ? [...current, suggestion.key] : current.filter((k) => k !== suggestion.key),
                )
              }}
            />
            <label htmlFor={`suggestion-${suggestion.key}`} className="flex flex-1 flex-col">
              <span className="font-medium">
                {suggestion.category}: {suggestion.description}
              </span>
              <span className="text-muted-foreground">
                {money(suggestion.amount, suggestions.data.currency)}
                {suggestion.existingAmount
                  ? ` (now ${money(suggestion.existingAmount, suggestions.data.currency)})`
                  : ''}
              </span>
            </label>
          </li>
        ))}
      </ul>
      <Button
        className="self-start"
        disabled={picked.length === 0 || accept.isPending}
        onClick={() => {
          accept.mutate(
            { eventId, keys: picked },
            {
              onSuccess: () => {
                setPicked([])
                toast.success('Suggested lines added.')
              },
              onError: (error) => {
                toastMutationError(error)
              },
            },
          )
        }}
      >
        {accept.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
        Accept selected
      </Button>
    </Section>
  )
}
