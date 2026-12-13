import { Loader2, Plus } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { FormAlert, FormField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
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
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { APPROVAL_TABS } from '@/features/admin/section-links'
import { ConditionBuilder } from '@/features/admin/condition-builder'
import { fromCondition, rowError, toCondition } from '@/features/admin/rules'
import { roleLabel } from '@/features/admin/labels'
import { SectionTabs, SelectField } from '@/features/admin/ui'
import { useApprovalPolicies, useCreateApprovalPolicy, useUpdateApprovalPolicy } from '@/features/approvals/api'
import type { ApprovalPolicy, ApprovalPolicyInput } from '@/lib/api/types'
import { describeError } from '@/lib/errors'
import { usePageMeta } from '@/lib/seo'

/** Roles that can decide approvals (they hold approvals.decide_assigned in the seeded matrix). */
const APPROVER_ROLES = ['EventApprover', 'SystemAdministrator']

/** /admin/approvals/policies: which requests need whose approval, and how many. */
export function PoliciesPage() {
  usePageMeta({ title: 'Approval policies' })
  const policies = useApprovalPolicies()
  const [editing, setEditing] = useState<ApprovalPolicy | 'new' | null>(null)

  return (
    <>
      <PageHeader
        title="Approval policies"
        description="The first active policy that matches, by sort order, decides who approves a request."
        actions={
          <Button
            onClick={() => {
              setEditing('new')
            }}
          >
            <Plus aria-hidden="true" />
            New policy
          </Button>
        }
      />
      <SectionTabs label="Approval screens" tabs={APPROVAL_TABS} />
      {policies.isPending ? (
        <LoadingState label="Loading policies…" />
      ) : policies.isError ? (
        <ErrorState error={policies.error} onRetry={() => void policies.refetch()} />
      ) : policies.data.length === 0 ? (
        <EmptyState title="No policies" />
      ) : (
        <ul className="divide-y rounded-xl border bg-card">
          {policies.data.map((policy) => (
            <li
              key={policy.id}
              className="flex flex-col gap-2 px-4 py-3 text-sm sm:flex-row sm:items-center sm:justify-between"
            >
              <div>
                <p className="font-medium">{policy.name}</p>
                <p className="text-muted-foreground">
                  Order {policy.sortOrder} · {policy.appliesTo} · {policy.minApprovals} approval(s) from{' '}
                  {roleLabel(policy.requiredRole)}
                  {policy.isActive ? '' : ' · inactive'}
                </p>
              </div>
              <Button
                variant="outline"
                size="sm"
                onClick={() => {
                  setEditing(policy)
                }}
              >
                Edit
              </Button>
            </li>
          ))}
        </ul>
      )}
      {editing ? (
        <PolicyDialog
          policy={editing === 'new' ? null : editing}
          onClose={() => {
            setEditing(null)
          }}
        />
      ) : null}
    </>
  )
}

function PolicyDialog({ policy, onClose }: { policy: ApprovalPolicy | null; onClose: () => void }) {
  const create = useCreateApprovalPolicy()
  const update = useUpdateApprovalPolicy()
  const [name, setName] = useState(policy?.name ?? '')
  const [appliesTo, setAppliesTo] = useState(policy?.appliesTo ?? 'ManualEvent')
  const [requiredRole, setRequiredRole] = useState(policy?.requiredRole ?? 'EventApprover')
  const [minApprovals, setMinApprovals] = useState(String(policy?.minApprovals ?? 1))
  const [sortOrder, setSortOrder] = useState(String(policy?.sortOrder ?? 100))
  const [isActive, setIsActive] = useState(policy?.isActive ?? true)
  const [condition, setCondition] = useState(() => fromCondition(policy?.condition))
  const [submitted, setSubmitted] = useState(false)
  const [failure, setFailure] = useState<string>()

  const count = Number(minApprovals)
  const order = Number(sortOrder)
  const nameError = name.trim() ? undefined : 'Enter a name.'
  const countError = Number.isInteger(count) && count >= 1 ? undefined : 'Enter a whole number of at least 1.'
  const orderError = sortOrder.trim() !== '' && Number.isInteger(order) ? undefined : 'Enter a whole number.'

  const save = async () => {
    setSubmitted(true)
    setFailure(undefined)
    if (nameError || countError || orderError || condition.rows.some(rowError)) return
    const input: ApprovalPolicyInput = {
      name: name.trim(),
      appliesTo,
      requiredRole,
      minApprovals: count,
      sortOrder: order,
      isActive,
      condition: toCondition(condition),
    }
    try {
      if (policy) await update.mutateAsync({ id: policy.id, version: policy.version, input })
      else await create.mutateAsync(input)
      toast.success('Policy saved')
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
      <DialogContent className="max-h-[90dvh] overflow-y-auto sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>{policy ? 'Edit policy' : 'New policy'}</DialogTitle>
          <DialogDescription>Applies to requests submitted from now on.</DialogDescription>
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
          <FormField
            id="policy-name"
            label="Name"
            value={name}
            error={submitted ? nameError : undefined}
            onChange={(e) => {
              setName(e.target.value)
            }}
          />
          <div className="grid gap-4 sm:grid-cols-2">
            <SelectField
              label="Applies to"
              value={appliesTo}
              onChange={(e) => {
                setAppliesTo(e.target.value as ApprovalPolicy['appliesTo'])
              }}
            >
              <option value="ManualEvent">Events submitted by hand</option>
              <option value="Proposal">AI proposals</option>
            </SelectField>
            <SelectField
              label="Approver role"
              value={requiredRole}
              onChange={(e) => {
                setRequiredRole(e.target.value)
              }}
            >
              {APPROVER_ROLES.map((role) => (
                <option key={role} value={role}>
                  {roleLabel(role)}
                </option>
              ))}
            </SelectField>
            <FormField
              id="policy-min"
              label="Approvals needed"
              type="number"
              min={1}
              value={minApprovals}
              error={submitted ? countError : undefined}
              onChange={(e) => {
                setMinApprovals(e.target.value)
              }}
            />
            <FormField
              id="policy-order"
              label="Sort order"
              type="number"
              value={sortOrder}
              error={submitted ? orderError : undefined}
              onChange={(e) => {
                setSortOrder(e.target.value)
              }}
            />
          </div>
          <ConditionBuilder value={condition} onChange={setCondition} showErrors={submitted} />
          <div className="flex items-center gap-2">
            <Switch id="policy-active" checked={isActive} onCheckedChange={setIsActive} />
            <Label htmlFor="policy-active">Active</Label>
          </div>
          <DialogFooter>
            <Button type="submit" disabled={create.isPending || update.isPending}>
              {create.isPending || update.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
              Save policy
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
