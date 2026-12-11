import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertCircle, Loader2, LogOut } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Button } from '@/components/ui/button'
import { getMe, logout } from '@/features/auth/api'

/** The signed-in user's account: who they are, their roles and what they may do. */
export function MePage() {
  const queryClient = useQueryClient()
  const [signingOut, setSigningOut] = useState(false)
  const me = useQuery({ queryKey: ['me'], queryFn: ({ signal }) => getMe(signal) })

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
    <main className="mx-auto flex min-h-svh max-w-2xl flex-col gap-6 p-6">
      <header className="flex items-center justify-between gap-4">
        <Link to="/" className="text-lg font-semibold tracking-tight">
          EventFlow AI
        </Link>
        <div className="flex gap-2">
          <Button variant="outline" size="sm" disabled={signingOut} onClick={() => void signOut(true)}>
            Sign out everywhere
          </Button>
          <Button size="sm" disabled={signingOut} onClick={() => void signOut(false)}>
            <LogOut aria-hidden="true" />
            Sign out
          </Button>
        </div>
      </header>

      <h1 className="text-3xl font-bold tracking-tight">My account</h1>

      {me.isPending ? (
        <p role="status" className="flex items-center gap-2 text-muted-foreground">
          <Loader2 className="animate-spin" aria-hidden="true" />
          Loading…
        </p>
      ) : me.isError ? (
        <p role="alert" className="flex items-center gap-2 text-destructive">
          <AlertCircle aria-hidden="true" />
          Could not load your account: {me.error.message}
        </p>
      ) : (
        <section className="flex flex-col gap-4 rounded-xl border p-6">
          <dl className="grid grid-cols-[max-content_1fr] gap-x-6 gap-y-2 text-sm">
            <dt className="text-muted-foreground">Name</dt>
            <dd>
              {me.data.firstName} {me.data.lastName}
            </dd>
            <dt className="text-muted-foreground">E-mail</dt>
            <dd>{me.data.email}</dd>
            <dt className="text-muted-foreground">Time zone</dt>
            <dd>{me.data.timeZone}</dd>
            <dt className="text-muted-foreground">Roles</dt>
            <dd>{me.data.roles.join(', ') || 'None'}</dd>
          </dl>
          <details className="text-sm">
            <summary className="cursor-pointer text-muted-foreground">
              Permissions ({me.data.permissions.length})
            </summary>
            <ul className="mt-2 grid grid-cols-2 gap-1 font-mono text-xs">
              {me.data.permissions.map((permission) => (
                <li key={permission}>{permission}</li>
              ))}
            </ul>
          </details>
        </section>
      )}
    </main>
  )
}
