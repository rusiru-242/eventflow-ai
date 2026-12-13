import { useState } from 'react'
import { useParams } from 'react-router-dom'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { useAuditLogs, useRoles, useSetUserLock, useSetUserRoles, useUser } from '@/features/admin/api'
import { RoleCheck } from '@/features/admin/role-check'
import { roleLabel } from '@/features/admin/labels'
import { Facts } from '@/features/admin/ui'
import { usePermission } from '@/features/auth/session'
import { runMutation } from '@/features/organizer/feedback'
import type { UserSummary } from '@/lib/api/types'
import { relativeTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

/** /admin/users/:id: roles, lock state and what recently happened to the account. */
export function UserDetailPage() {
  const { id = '' } = useParams()
  const user = useUser(id)
  usePageMeta({ title: user.data ? `${user.data.firstName} ${user.data.lastName}` : 'User' })

  if (user.isPending) return <LoadingState label="Loading the user…" rows={4} />
  if (user.isError) {
    return (
      <>
        <PageHeader title="User" />
        <ErrorState error={user.error} onRetry={() => void user.refetch()} />
      </>
    )
  }
  const u = user.data
  return (
    <>
      <PageHeader title={`${u.firstName} ${u.lastName}`} description={u.email} actions={<LockButton user={u} />} />
      <Facts
        rows={[
          ['E-mail confirmed', u.emailConfirmed ? 'Yes' : 'No'],
          ['Account', u.isLockedOut ? 'Locked' : 'Not locked'],
        ]}
      />
      <RolesEditor key={u.roles.join(',')} user={u} />
      <RecentAudit userId={u.id} />
    </>
  )
}

function LockButton({ user }: { user: UserSummary }) {
  const lock = useSetUserLock()
  const run = (locked: boolean) =>
    void runMutation(lock.mutateAsync({ id: user.id, locked }), locked ? 'Account locked' : 'Account unlocked')
  if (user.isLockedOut) {
    return (
      <Button
        variant="outline"
        disabled={lock.isPending}
        onClick={() => {
          run(false)
        }}
      >
        Unlock account
      </Button>
    )
  }
  return (
    <ConfirmDialog
      title="Lock this account?"
      description="The user is signed out everywhere and cannot sign in until you unlock the account."
      confirmLabel="Lock account"
      destructive
      onConfirm={() => {
        run(true)
      }}
      trigger={
        <Button variant="destructive" disabled={lock.isPending}>
          Lock account
        </Button>
      }
    />
  )
}

function RolesEditor({ user }: { user: UserSummary }) {
  const roles = useRoles()
  const save = useSetUserRoles()
  const [selected, setSelected] = useState(user.roles)
  const changed = [...selected].sort().join() !== [...user.roles].sort().join()

  return (
    <Section
      title="Roles"
      description="Saving signs the user out so the new roles apply. You cannot remove your own administrator role, and the last administrator can be neither demoted nor locked."
    >
      {roles.isPending ? (
        <LoadingState label="Loading roles…" />
      ) : roles.isError ? (
        <ErrorState error={roles.error} onRetry={() => void roles.refetch()} />
      ) : (
        <div className="flex flex-col gap-2 rounded-xl border bg-card p-5">
          {roles.data.map((role) => (
            <RoleCheck
              key={role.id}
              role={role.name}
              checked={selected.includes(role.name)}
              onChange={(checked) => {
                setSelected((s) => (checked ? [...s, role.name] : s.filter((r) => r !== role.name)))
              }}
            />
          ))}
          <div>
            <ConfirmDialog
              title="Change roles?"
              description={`New roles: ${selected.map(roleLabel).join(', ') || 'none'}.`}
              confirmLabel="Save roles"
              onConfirm={() => void runMutation(save.mutateAsync({ id: user.id, roles: selected }), 'Roles saved')}
              trigger={<Button disabled={!changed || save.isPending}>Save roles</Button>}
            />
          </div>
        </div>
      )}
    </Section>
  )
}

function RecentAudit({ userId }: { userId: string }) {
  const canRead = usePermission('audit.read')
  const logs = useAuditLogs({ entityId: userId, pageSize: 10 }, canRead)
  if (!canRead) return null
  return (
    <Section title="Recent changes to this account">
      {logs.isPending ? (
        <LoadingState label="Loading audit entries…" />
      ) : logs.isError ? (
        <ErrorState error={logs.error} onRetry={() => void logs.refetch()} />
      ) : logs.data.items.length === 0 ? (
        <EmptyState title="No audit entries" />
      ) : (
        <ul className="divide-y rounded-xl border bg-card text-sm">
          {logs.data.items.map((entry) => (
            <li key={entry.id} className="flex justify-between gap-3 px-4 py-3">
              <span>
                <span className="font-medium">{entry.action}</span> · {entry.actorName ?? entry.actorType}
              </span>
              <time className="text-muted-foreground" dateTime={entry.occurredAt}>
                {relativeTime(entry.occurredAt)}
              </time>
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}
