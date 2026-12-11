import { zodResolver } from '@hookform/resolvers/zod'
import { Loader2 } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { Link, useSearchParams } from 'react-router-dom'
import { z } from 'zod'
import { Button } from '@/components/ui/button'
import { newPasswordSchema, resetPassword } from '@/features/auth/api'
import { AuthLayout } from '@/features/auth/components/auth-layout'
import { FormAlert, FormField } from '@/features/auth/components/form-field'
import { applyApiError } from '@/features/auth/form-errors'
import { ApiError } from '@/lib/api-client'

const resetSchema = z
  .object({ newPassword: newPasswordSchema, confirmPassword: z.string() })
  .refine((form) => form.newPassword === form.confirmPassword, {
    path: ['confirmPassword'],
    error: 'The passwords do not match.',
  })

type ResetForm = z.infer<typeof resetSchema>

/** Landing page for the link in the reset e-mail: /reset-password?userId=...&token=... */
export function ResetPasswordPage() {
  const [searchParams] = useSearchParams()
  const userId = searchParams.get('userId') ?? ''
  const token = searchParams.get('token') ?? ''
  const [done, setDone] = useState(false)

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<ResetForm>({
    resolver: zodResolver(resetSchema),
    defaultValues: { newPassword: '', confirmPassword: '' },
  })

  const onSubmit = handleSubmit(async ({ newPassword }) => {
    try {
      await resetPassword(userId, token, newPassword)
      setDone(true)
    } catch (error) {
      if (error instanceof ApiError && ('token' in error.fieldErrors || 'userId' in error.fieldErrors)) {
        setError('root', { message: 'This reset link is invalid or has expired. Request a new one.' })
      } else {
        applyApiError(error, setError, ['newPassword'])
      }
    }
  })

  const signIn = (
    <Link to="/login" className="font-medium text-primary underline-offset-4 hover:underline">
      Go to sign in
    </Link>
  )

  if (!userId || !token) {
    return (
      <AuthLayout title="Link not valid" footer={signIn}>
        <p role="alert" className="text-sm text-destructive">
          This reset link is incomplete.{' '}
          <Link to="/forgot-password" className="underline">
            Request a new one
          </Link>
          .
        </p>
      </AuthLayout>
    )
  }

  if (done) {
    return (
      <AuthLayout title="Password changed" footer={signIn}>
        <p role="status" className="text-sm">
          Your password has been changed and you have been signed out everywhere. Sign in with the new password.
        </p>
      </AuthLayout>
    )
  }

  return (
    <AuthLayout title="Choose a new password" footer={signIn}>
      <form noValidate onSubmit={(event) => void onSubmit(event)} className="flex flex-col gap-4">
        <FormAlert message={errors.root?.message} />
        <FormField
          id="newPassword"
          label="New password"
          type="password"
          autoComplete="new-password"
          error={errors.newPassword?.message}
          {...register('newPassword')}
        />
        <FormField
          id="confirmPassword"
          label="Confirm new password"
          type="password"
          autoComplete="new-password"
          error={errors.confirmPassword?.message}
          {...register('confirmPassword')}
        />
        <Button type="submit" disabled={isSubmitting}>
          {isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
          Set new password
        </Button>
      </form>
    </AuthLayout>
  )
}
