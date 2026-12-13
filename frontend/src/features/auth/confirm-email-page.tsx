import { useQuery } from '@tanstack/react-query'
import { Loader2 } from 'lucide-react'
import { Link, useSearchParams } from 'react-router-dom'
import { confirmEmail } from '@/features/auth/api'
import { AuthLayout } from '@/features/auth/components/auth-layout'

/** Landing page for the link in the confirmation e-mail: /confirm-email?userId=...&token=... */
export function ConfirmEmailPage() {
  const [searchParams] = useSearchParams()
  const userId = searchParams.get('userId') ?? ''
  const token = searchParams.get('token') ?? ''
  const hasLink = userId.length > 0 && token.length > 0

  // A query (not a mutation) so the request is sent once even when React StrictMode mounts twice.
  const confirmation = useQuery({
    queryKey: ['auth', 'confirm-email', userId, token],
    queryFn: async () => {
      await confirmEmail(userId, token)
      return true
    },
    enabled: hasLink,
    retry: false,
    staleTime: Infinity,
    gcTime: Infinity,
  })

  const signIn = (
    <Link to="/login" className="font-medium text-primary underline-offset-4 hover:underline">
      Go to sign in
    </Link>
  )

  if (!hasLink || confirmation.isError) {
    return (
      <AuthLayout title="Link not valid" footer={signIn}>
        <p role="alert" className="text-sm text-destructive">
          This confirmation link is invalid or has expired.
        </p>
      </AuthLayout>
    )
  }

  if (confirmation.isPending) {
    return (
      <AuthLayout title="Confirming your e-mail">
        <p role="status" className="flex items-center gap-2 text-sm text-muted-foreground">
          <Loader2 className="animate-spin" aria-hidden="true" />
          One moment…
        </p>
      </AuthLayout>
    )
  }

  return (
    <AuthLayout title="E-mail confirmed" footer={signIn}>
      <p role="status" className="text-sm">
        Your e-mail address is confirmed. You can now sign in.
      </p>
      <p className="mt-2 text-sm text-muted-foreground">
        If an administrator created your account, use{' '}
        <Link to="/forgot-password" className="font-medium text-primary underline underline-offset-4">
          Forgot password
        </Link>{' '}
        to choose a password first.
      </p>
    </AuthLayout>
  )
}
