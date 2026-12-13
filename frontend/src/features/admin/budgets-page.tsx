import type { ColumnDef } from '@tanstack/react-table'
import { Loader2, Plus } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { toast } from 'sonner'
import { DataTable } from '@/components/data-table'
import { FormAlert, FormField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { useBudgetList } from '@/features/admin/api'
import { BUDGET_CATEGORIES, ruleErrors, ruleParameters, RULE_TYPES, type RuleForm } from '@/features/admin/rules'
import { PAGE_SIZE, SelectField } from '@/features/admin/ui'
import { usePermission } from '@/features/auth/session'
import { useBudgetRules, useCreateBudgetRule, useUpdateBudgetRule } from '@/features/budgets/api'
import { runMutation } from '@/features/organizer/feedback'
import type { BudgetListItem, BudgetRule } from '@/lib/api/types'
import { formatMoney } from '@/lib/dates'
import { describeError } from '@/lib/errors'
import { usePageMeta } from '@/lib/seo'
import { statusLabel } from '@/lib/statuses'

/** A zero budget figure is "0.00", not "Free". */
const money = (amount: string, currency: string) =>
  Number(amount) === 0 ? `${currency} 0.00` : formatMoney(amount, currency)

const columns: ColumnDef<BudgetListItem>[] = [
  {
    id: 'event',
    header: 'Event',
    cell: ({ row }) => (
      <div className="flex flex-col">
        <Link to={`/admin/events/${row.original.eventId}`} className="font-medium hover:underline">
          {row.original.eventTitle}
        </Link>
        <span className="text-xs text-muted-foreground">
          Event {statusLabel(row.original.eventStatus).toLowerCase()} · budget {row.original.status.toLowerCase()}
        </span>
      </div>
    ),
  },
  { id: 'limit', header: 'Limit', cell: ({ row }) => money(row.original.totalLimit, row.original.currency) },
  { id: 'planned', header: 'Planned', cell: ({ row }) => money(row.original.planned, row.original.currency) },
  {
    id: 'rules',
    header: 'Rules',
    cell: ({ row }) => {
      const b = row.original
      const notes = [
        b.overLimit ? 'Over limit' : '',
        b.hasBlockingFailures ? 'Blocking failure' : '',
        b.warningCount > 0 ? `${String(b.warningCount)} warning(s)` : '',
      ].filter(Boolean)
      return notes.length > 0 ? notes.join(' · ') : 'All pass'
    },
  },
]

/** /admin/budgets: every event budget, and the rules they are checked against. */
export function BudgetsPage() {
  usePageMeta({ title: 'Budgets & rules' })
  const canList = usePermission(['budgets.read_any', 'budgets.manage_any'])
  const canSeeRules = usePermission(['budget_rules.manage', 'budgets.read_any'])
  return (
    <>
      <PageHeader title="Budgets & rules" description="Planned spending across events and the rules that check it." />
      {canList ? <BudgetTable /> : null}
      {canSeeRules ? <Rules /> : null}
    </>
  )
}

function BudgetTable() {
  const [q, setQ] = useState('')
  const [only, setOnly] = useState('')
  const [page, setPage] = useState(1)
  const budgets = useBudgetList({
    page,
    pageSize: PAGE_SIZE,
    ...(q.trim() ? { q: q.trim() } : {}),
    ...(only === 'overLimit' ? { overLimit: true } : {}),
    ...(only === 'blocking' ? { hasBlockingFailures: true } : {}),
  })
  return (
    <Section title="Event budgets">
      <div className="flex flex-wrap items-end gap-3">
        <div className="flex flex-col gap-2">
          <Label htmlFor="budget-search">Search</Label>
          <Input
            id="budget-search"
            type="search"
            placeholder="Event title"
            value={q}
            onChange={(e) => {
              setQ(e.target.value)
              setPage(1)
            }}
          />
        </div>
        <SelectField
          label="Show"
          value={only}
          onChange={(e) => {
            setOnly(e.target.value)
            setPage(1)
          }}
        >
          <option value="">All budgets</option>
          <option value="overLimit">Over limit</option>
          <option value="blocking">With blocking failures</option>
        </SelectField>
      </div>
      <DataTable
        caption="Event budgets"
        columns={columns}
        data={budgets.data?.items}
        isLoading={budgets.isPending}
        error={budgets.error}
        onRetry={() => void budgets.refetch()}
        emptyTitle="No budgets match"
        getRowId={(row) => row.budgetId}
        {...(budgets.data
          ? {
              pagination: {
                page,
                pageSize: PAGE_SIZE,
                totalCount: budgets.data.totalCount,
                onPageChange: setPage,
              },
            }
          : {})}
      />
    </Section>
  )
}

function describeRule(rule: BudgetRule): string {
  const parameters = (rule.parameters ?? {}) as Record<string, unknown>
  const type = RULE_TYPES[rule.ruleType]
  const parts: string[] = [type.label]
  if (type.category) parts.push(String(parameters.category))
  if (type.percent) parts.push(`${String(parameters[type.percent])}%`)
  return parts.join(' · ')
}

function Rules() {
  const canManage = usePermission('budget_rules.manage')
  const rules = useBudgetRules()
  const update = useUpdateBudgetRule()
  const [editing, setEditing] = useState<BudgetRule | 'new' | null>(null)

  return (
    <Section
      title="Budget rules"
      description="Blocking rules stop submission and scheduling; warnings are shown to the approver."
      actions={
        canManage ? (
          <Button
            onClick={() => {
              setEditing('new')
            }}
          >
            <Plus aria-hidden="true" />
            New rule
          </Button>
        ) : null
      }
    >
      {rules.isPending ? (
        <LoadingState label="Loading rules…" />
      ) : rules.isError ? (
        <ErrorState error={rules.error} onRetry={() => void rules.refetch()} />
      ) : rules.data.length === 0 ? (
        <EmptyState title="No rules" />
      ) : (
        <ul className="divide-y rounded-xl border bg-card">
          {rules.data.map((rule) => (
            <li key={rule.id} className="flex flex-col gap-2 px-4 py-3 sm:flex-row sm:items-center sm:justify-between">
              <div className="text-sm">
                <p className="font-medium">
                  {rule.name} <code className="text-xs text-muted-foreground">{rule.code}</code>
                </p>
                <p className="text-muted-foreground">
                  {describeRule(rule)} · {rule.severity}
                  {rule.isActive ? '' : ' · inactive'}
                </p>
              </div>
              {canManage ? (
                <div className="flex items-center gap-3">
                  <Switch
                    aria-label={`${rule.name} is active`}
                    checked={rule.isActive}
                    disabled={update.isPending}
                    onCheckedChange={(isActive) =>
                      void runMutation(
                        update.mutateAsync({
                          id: rule.id,
                          version: rule.version,
                          input: {
                            name: rule.name,
                            ruleType: rule.ruleType,
                            parameters: rule.parameters,
                            severity: rule.severity,
                            isActive,
                          },
                        }),
                        isActive ? 'Rule activated' : 'Rule deactivated',
                        () => void rules.refetch(),
                      )
                    }
                  />
                  <Button
                    variant="outline"
                    size="sm"
                    onClick={() => {
                      setEditing(rule)
                    }}
                  >
                    Edit
                  </Button>
                </div>
              ) : null}
            </li>
          ))}
        </ul>
      )}
      {editing ? (
        <RuleDialog
          rule={editing === 'new' ? null : editing}
          onClose={() => {
            setEditing(null)
          }}
        />
      ) : null}
    </Section>
  )
}

function initialRule(rule: BudgetRule | null): RuleForm {
  if (!rule) {
    return {
      code: '',
      name: '',
      ruleType: 'CategoryShareMax',
      severity: 'Warning',
      category: 'Venue',
      percent: '50',
      isActive: true,
    }
  }
  const parameters = (rule.parameters ?? {}) as Record<string, unknown>
  const percentName = RULE_TYPES[rule.ruleType].percent
  return {
    code: rule.code,
    name: rule.name,
    ruleType: rule.ruleType,
    severity: rule.severity,
    category: typeof parameters.category === 'string' ? parameters.category : 'Venue',
    percent: percentName ? String(parameters[percentName]) : '50',
    isActive: rule.isActive,
  }
}

function RuleDialog({ rule, onClose }: { rule: BudgetRule | null; onClose: () => void }) {
  const create = useCreateBudgetRule()
  const update = useUpdateBudgetRule()
  const [form, setForm] = useState(() => initialRule(rule))
  const [submitted, setSubmitted] = useState(false)
  const [failure, setFailure] = useState<string>()
  const errors = submitted ? ruleErrors(form, !rule) : {}
  const type = RULE_TYPES[form.ruleType]
  const set = <K extends keyof RuleForm>(key: K, value: RuleForm[K]) => {
    setForm((f) => ({ ...f, [key]: value }))
  }

  const save = async () => {
    setSubmitted(true)
    setFailure(undefined)
    if (Object.keys(ruleErrors(form, !rule)).length > 0) return
    const input = {
      name: form.name.trim(),
      ruleType: form.ruleType,
      severity: form.severity,
      parameters: ruleParameters(form),
      isActive: form.isActive,
    }
    try {
      if (rule) await update.mutateAsync({ id: rule.id, version: rule.version, input })
      else await create.mutateAsync({ ...input, code: form.code.trim() })
      toast.success('Rule saved')
      onClose()
    } catch (error) {
      const { title, detail } = describeError(error)
      setFailure(detail ?? title)
    }
  }

  return (
    <Dialog
      open
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
    >
      <DialogContent className="max-h-[90dvh] overflow-y-auto">
        <DialogHeader>
          <DialogTitle>{rule ? 'Edit rule' : 'New rule'}</DialogTitle>
          <DialogDescription>Applies to every budget evaluation from now on.</DialogDescription>
        </DialogHeader>
        <form
          noValidate
          className="flex flex-col gap-4"
          onSubmit={(e) => {
            e.preventDefault()
            void save()
          }}
        >
          <FormAlert message={failure} />
          {rule ? null : (
            <FormField
              id="rule-code"
              label="Code"
              value={form.code}
              error={errors.code}
              onChange={(e) => {
                set('code', e.target.value)
              }}
            />
          )}
          <FormField
            id="rule-name"
            label="Name"
            value={form.name}
            error={errors.name}
            onChange={(e) => {
              set('name', e.target.value)
            }}
          />
          <SelectField
            label="Rule type"
            value={form.ruleType}
            onChange={(e) => {
              set('ruleType', e.target.value as RuleForm['ruleType'])
            }}
          >
            {Object.entries(RULE_TYPES).map(([value, t]) => (
              <option key={value} value={value}>
                {t.label}
              </option>
            ))}
          </SelectField>
          {type.category ? (
            <SelectField
              label="Category"
              value={form.category}
              onChange={(e) => {
                set('category', e.target.value)
              }}
            >
              {BUDGET_CATEGORIES.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </SelectField>
          ) : null}
          {type.percent ? (
            <FormField
              id="rule-percent"
              label="Percent"
              inputMode="decimal"
              value={form.percent}
              error={errors.percent}
              onChange={(e) => {
                set('percent', e.target.value)
              }}
            />
          ) : null}
          <SelectField
            label="Severity"
            value={form.severity}
            onChange={(e) => {
              set('severity', e.target.value as RuleForm['severity'])
            }}
          >
            <option value="Warning">Warning</option>
            <option value="Blocking">Blocking</option>
          </SelectField>
          <div className="flex items-center gap-2">
            <Switch
              id="rule-active"
              checked={form.isActive}
              onCheckedChange={(on) => {
                set('isActive', on)
              }}
            />
            <Label htmlFor="rule-active">Active</Label>
          </div>
          <DialogFooter>
            <Button type="submit" disabled={create.isPending || update.isPending}>
              {create.isPending || update.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
              Save rule
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
