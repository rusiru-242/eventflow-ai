import { Loader2 } from 'lucide-react'
import { Fragment, useState } from 'react'
import { toast } from 'sonner'
import { FormAlert, TextareaField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { usePermissionCatalog, useRolePermissions, useRoles, useSetRolePermissions } from '@/features/admin/api'
import { roleLabel } from '@/features/admin/labels'
import type { PermissionInfo, RolePermissions, RoleSummary } from '@/lib/api/types'
import { describeError } from '@/lib/errors'
import { usePageMeta } from '@/lib/seo'

/** The API refuses to remove anything from this role, so the matrix shows it read-only. */
const PROTECTED_ROLE = 'SystemAdministrator'

/** /admin/roles: which role holds which permission. */
export function RolesPage() {
  usePageMeta({ title: 'Roles & permissions' })
  const roles = useRoles()
  const catalog = usePermissionCatalog()
  const granted = useRolePermissions(roles.data)
  const error = roles.error ?? catalog.error ?? granted.error

  return (
    <>
      <PageHeader
        title="Roles & permissions"
        description="Members of a role get changes the next time their session refreshes. The system administrator role always has every permission and cannot be edited."
      />
      {error ? (
        <ErrorState
          error={error}
          onRetry={() => {
            void roles.refetch()
            void catalog.refetch()
            void granted.refetch()
          }}
        />
      ) : roles.data && catalog.data && granted.data ? (
        <Matrix key={granted.dataUpdatedAt} roles={roles.data} permissions={catalog.data} granted={granted.data} />
      ) : (
        <LoadingState label="Loading the permission matrix…" rows={8} />
      )}
    </>
  )
}

function toSets(granted: RolePermissions[]): Record<string, string[]> {
  return Object.fromEntries(granted.map((r) => [r.roleId, [...r.permissions].sort()]))
}

function Matrix({
  roles,
  permissions,
  granted,
}: {
  roles: RoleSummary[]
  permissions: PermissionInfo[]
  granted: RolePermissions[]
}) {
  const [saved] = useState(() => toSets(granted))
  const [draft, setDraft] = useState(saved)
  const [confirming, setConfirming] = useState(false)
  const changed = roles.filter((role) => (draft[role.id] ?? []).join() !== (saved[role.id] ?? []).join())
  const modules = [...new Set(permissions.map((p) => p.module))]

  const toggle = (roleId: string, code: string, on: boolean) => {
    setDraft((current) => {
      const set = current[roleId] ?? []
      return { ...current, [roleId]: (on ? [...set, code] : set.filter((c) => c !== code)).sort() }
    })
  }

  return (
    <div className="flex flex-col gap-4">
      <div
        className="max-h-[70dvh] overflow-auto rounded-xl border bg-card"
        role="region"
        aria-label="Permission matrix"
        tabIndex={0}
      >
        <table className="w-full min-w-max border-collapse text-sm">
          <caption className="sr-only">Permissions by role</caption>
          <thead className="sticky top-0 z-10 bg-card">
            <tr className="border-b">
              <th scope="col" className="sticky left-0 bg-card px-3 py-2 text-left">
                Permission
              </th>
              {roles.map((role) => (
                <th key={role.id} scope="col" className="px-3 py-2 text-center font-medium">
                  {roleLabel(role.name)}
                  <span className="block text-xs font-normal text-muted-foreground">
                    {role.userCount} {role.userCount === 1 ? 'user' : 'users'}
                  </span>
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {modules.map((module) => (
              <Fragment key={module}>
                <tr className="border-b bg-muted">
                  <th scope="colgroup" colSpan={roles.length + 1} className="px-3 py-1.5 text-left">
                    {module}
                  </th>
                </tr>
                {permissions
                  .filter((p) => p.module === module)
                  .map((permission) => (
                    <tr key={permission.code} className="border-b last:border-0">
                      <th scope="row" className="sticky left-0 bg-card px-3 py-2 text-left font-normal">
                        <code className="text-xs">{permission.code}</code>
                        <span className="block max-w-72 text-xs whitespace-normal text-muted-foreground">
                          {permission.description}
                        </span>
                      </th>
                      {roles.map((role) => (
                        <td key={role.id} className="px-3 py-2 text-center">
                          <Checkbox
                            aria-label={`${roleLabel(role.name)}: ${permission.code}`}
                            checked={(draft[role.id] ?? []).includes(permission.code)}
                            disabled={role.name === PROTECTED_ROLE}
                            onCheckedChange={(value) => {
                              toggle(role.id, permission.code, value === true)
                            }}
                          />
                        </td>
                      ))}
                    </tr>
                  ))}
              </Fragment>
            ))}
          </tbody>
        </table>
      </div>
      <div className="flex flex-wrap items-center gap-3">
        <Button
          disabled={changed.length === 0}
          onClick={() => {
            setConfirming(true)
          }}
        >
          Save changes
        </Button>
        <Button
          variant="outline"
          disabled={changed.length === 0}
          onClick={() => {
            setDraft(saved)
          }}
        >
          Discard
        </Button>
        <p className="text-sm text-muted-foreground" aria-live="polite">
          {changed.length === 0 ? 'No unsaved changes' : `Unsaved: ${changed.map((r) => roleLabel(r.name)).join(', ')}`}
        </p>
      </div>
      <ReasonDialog
        open={confirming}
        onClose={() => {
          setConfirming(false)
        }}
        changes={changed.map((role) => ({
          role,
          permissions: draft[role.id] ?? [],
          added: (draft[role.id] ?? []).filter((c) => !(saved[role.id] ?? []).includes(c)),
          removed: (saved[role.id] ?? []).filter((c) => !(draft[role.id] ?? []).includes(c)),
        }))}
      />
    </div>
  )
}

interface Change {
  role: RoleSummary
  permissions: string[]
  added: string[]
  removed: string[]
}

function ReasonDialog({ open, onClose, changes }: { open: boolean; onClose: () => void; changes: Change[] }) {
  const save = useSetRolePermissions()
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string>()

  const submit = async () => {
    if (reason.trim().length < 3) {
      setError('Say why (at least 3 characters).')
      return
    }
    try {
      for (const change of changes) {
        await save.mutateAsync({ id: change.role.id, permissions: change.permissions, reason: reason.trim() })
      }
      toast.success('Permissions saved')
      setReason('')
      setError(undefined)
      onClose()
    } catch (failure) {
      const { title, detail } = describeError(failure)
      setError(detail ?? title)
    }
  }

  return (
    <Dialog
      open={open}
      onOpenChange={(next) => {
        if (!next) onClose()
      }}
    >
      <DialogContent className="max-h-[90dvh] overflow-y-auto">
        <DialogHeader>
          <DialogTitle>Save permission changes</DialogTitle>
          <DialogDescription>The reason is stored in the audit log with the change.</DialogDescription>
        </DialogHeader>
        <ul className="flex flex-col gap-2 text-sm">
          {changes.map((change) => (
            <li key={change.role.id}>
              <span className="font-medium">{roleLabel(change.role.name)}</span>
              {change.added.length > 0 ? <span className="block">Adds: {change.added.join(', ')}</span> : null}
              {change.removed.length > 0 ? <span className="block">Removes: {change.removed.join(', ')}</span> : null}
            </li>
          ))}
        </ul>
        <FormAlert message={error} />
        <TextareaField
          id="permission-reason"
          label="Reason"
          value={reason}
          maxLength={500}
          onChange={(e) => {
            setReason(e.target.value)
          }}
        />
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            Cancel
          </Button>
          <Button disabled={save.isPending} onClick={() => void submit()}>
            {save.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
            Save
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
