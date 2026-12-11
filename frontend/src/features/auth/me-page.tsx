import { useQueryClient } from '@tanstack/react-query'
import { KeyRound, LogOut } from 'lucide-react'
import { useState } from 'react'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { ErrorState, LoadingState } from '@/components/states'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { logout } from '@/features/auth/api'
import { useCurrentUser } from '@/features/auth/session'

/** The signed-in user's account: who they are, their roles and what they may do (from GET /api/v1/me). */
export function MePage() {
  const queryClient = useQueryClient()
  const [signingOut, setSigningOut] = useState(false)
  const me = useCurrentUser()

  const signOut = async (everywhere: boolean) => {
    setSigningOut(true)
    try {
      await logout(everywhere)
    } catch {
      // The local session is cleared regardless; the protected route then shows the sign-in page.
    } finally {
      queryClient.clear()
    }
  }

  return (
    <>
      <PageHeader
        title="My account"
        description="Your details, roles and permissions as the API sees them."
        actions={
          <>
            <Button variant="outline" size="sm" disabled={signingOut} onClick={() => void signOut(true)}>
              Sign out everywhere
            </Button>
            <Button size="sm" disabled={signingOut} onClick={() => void signOut(false)}>
              <LogOut aria-hidden="true" />
              Sign out
            </Button>
          </>
        }
      />

      {me.isPending ? (
        <LoadingState label="Loading your account…" />
      ) : me.isError ? (
        <ErrorState error={me.error} onRetry={() => void me.refetch()} retrying={me.isFetching} />
      ) : (
        <>
          <section className="rounded-xl border bg-card p-6 shadow-card">
            <dl className="grid grid-cols-1 gap-x-8 gap-y-4 text-sm sm:grid-cols-[max-content_1fr]">
              <dt className="text-muted-foreground">Name</dt>
              <dd className="font-medium">
                {me.data.firstName} {me.data.lastName}
              </dd>
              <dt className="text-muted-foreground">E-mail</dt>
              <dd>{me.data.email}</dd>
              <dt className="text-muted-foreground">Time zone</dt>
              <dd>{me.data.timeZone}</dd>
              <dt className="text-muted-foreground">Roles</dt>
              <dd className="flex flex-wrap gap-1.5">
                {me.data.roles.length > 0
                  ? me.data.roles.map((role) => (
                      <Badge key={role} variant="secondary">
                        {role}
                      </Badge>
                    ))
                  : 'None'}
              </dd>
            </dl>
          </section>
          <Section
            title={`Permissions (${String(me.data.permissions.length)})`}
            description="What your roles allow. The API checks these on every request."
          >
            {me.data.permissions.length > 0 ? (
              <ul className="grid gap-1.5 rounded-xl border bg-card p-4 font-mono text-xs sm:grid-cols-2 lg:grid-cols-3">
                {me.data.permissions.map((permission) => (
                  <li key={permission} className="flex items-center gap-2">
                    <KeyRound className="size-3.5 text-muted-foreground" aria-hidden="true" />
                    {permission}
                  </li>
                ))}
              </ul>
            ) : (
              <p className="text-sm text-muted-foreground">No permissions.</p>
            )}
          </Section>
        </>
      )}
    </>
  )
}
