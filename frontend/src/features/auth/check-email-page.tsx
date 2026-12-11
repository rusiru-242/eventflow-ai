import { Link, useLocation } from 'react-router-dom'
import { AuthLayout } from '@/features/auth/components/auth-layout'

function emailFromState(state: unknown): string | null {
  if (typeof state === 'object' && state !== null && 'email' in state && typeof state.email === 'string') {
    return state.email
  }
  return null
}

/** Shown after registration: the account is unusable until the e-mail address is confirmed. */
export function CheckEmailPage() {
  const email = emailFromState(useLocation().state)

  return (
    <AuthLayout
      title="Check your e-mail"
      footer={
        <Link to="/login" className="font-medium text-primary underline-offset-4 hover:underline">
          Back to sign in
        </Link>
      }
    >
      <div role="status" className="flex flex-col gap-3 text-sm">
        <p>
          If the details are valid, we have sent a confirmation link to{' '}
          {email ? <strong>{email}</strong> : 'your e-mail address'}.
        </p>
        <p className="text-muted-foreground">Follow the link in that e-mail to activate your account, then sign in.</p>
      </div>
    </AuthLayout>
  )
}
