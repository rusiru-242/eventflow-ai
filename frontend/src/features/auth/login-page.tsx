import { zodResolver } from '@hookform/resolvers/zod'
import { Loader2 } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { Link, Navigate, useNavigate, useSearchParams } from 'react-router-dom'
import { z } from 'zod'
import { Button } from '@/components/ui/button'
import { preloadPortalChunks } from '@/app/route-modules'
import { emailSchema, login, safeReturnTo } from '@/features/auth/api'
import { AuthLayout } from '@/features/auth/components/auth-layout'
import { FormAlert, FormField } from '@/components/form-field'
import { applyApiError } from '@/features/auth/form-errors'
import { ApiError } from '@/lib/api-client'
import { useAuthStore } from '@/stores/auth-store'

const loginSchema = z.object({
  email: emailSchema,
  password: z.string().min(1, 'Enter your password.'),
})

type LoginForm = z.infer<typeof loginSchema>

export function LoginPage() {
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const requested = searchParams.get('returnTo')
  // An explicit return path wins; otherwise /portal sends the user to their home portal.
  const returnTo = requested === null ? '/portal' : safeReturnTo(requested)
  const status = useAuthStore((state) => state.status)
  const endReason = useAuthStore((state) => state.endReason)

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<LoginForm>({ resolver: zodResolver(loginSchema), defaultValues: { email: '', password: '' } })

  if (status === 'authenticated' && !isSubmitting) return <Navigate to={returnTo} replace />

  const onSubmit = handleSubmit(async ({ email, password }) => {
    try {
      await login(email, password)
      void preloadPortalChunks()
      await navigate(returnTo, { replace: true })
    } catch (error) {
      if (error instanceof ApiError && error.is('email-not-confirmed')) {
        setError('root', { message: 'Confirm your e-mail address first: follow the link in the e-mail we sent you.' })
      } else {
        applyApiError(error, setError, ['email', 'password'])
      }
    }
  })

  return (
    <AuthLayout
      title="Sign in"
      description={
        endReason === 'expired'
          ? 'Your session has ended. Sign in again.'
          : endReason === 'signed-out'
            ? 'You have signed out.'
            : 'Welcome back to EventFlow AI.'
      }
      footer={
        <>
          New here?{' '}
          <Link to="/register" className="font-medium text-primary underline-offset-4 hover:underline">
            Create an account
          </Link>
        </>
      }
    >
      <form noValidate onSubmit={(event) => void onSubmit(event)} className="flex flex-col gap-4">
        <FormAlert message={errors.root?.message} />
        <FormField
          id="email"
          label="E-mail"
          type="email"
          autoComplete="username"
          error={errors.email?.message}
          {...register('email')}
        />
        <FormField
          id="password"
          label="Password"
          type="password"
          autoComplete="current-password"
          error={errors.password?.message}
          {...register('password')}
        />
        <Button type="submit" disabled={isSubmitting}>
          {isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
          Sign in
        </Button>
        <Link
          to="/forgot-password"
          className="text-center text-sm text-muted-foreground underline-offset-4 hover:underline"
        >
          Forgot your password?
        </Link>
      </form>
    </AuthLayout>
  )
}
